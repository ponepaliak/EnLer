using System.Threading.Channels;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;

internal static class ExercisesApi
{
    internal record Start(int Level, int[]? Groups, int Limit, bool Mistakes, int? GenerateFor, string Difficulty = "B1", bool Adaptive = false);
    internal record Submission(string? Answer, bool Hint);

    internal static string Key(string s) => Regex.Replace(s.Trim().Replace('’', '\''), @"\s+", " ").ToUpperInvariant();
    static string[] Accepted(Word w) => w.Alternatives.Split(';', StringSplitOptions.RemoveEmptyEntries |
        StringSplitOptions.TrimEntries).Prepend(w.Term).Select(Key).ToArray();

    internal static string? Mask(string example, string term)
    {
        var regex = new Regex(@"(?<![\p{L}\p{N}])" + Regex.Escape(term) + @"(?![\p{L}\p{N}])",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (example.Contains("___") || regex.Count(example) != 1) return null;
        var masked = regex.Replace(example, "___");
        return masked.Any(char.IsLetter) ? masked : null;
    }

    public static void MapExercises(this RouteGroupBuilder api)
    {
        api.MapGet("/exercises", (VocabularyDb db) => db.Exercises.AsNoTracking().OrderByDescending(e => e.Id).ToListAsync());
        api.MapDelete("/exercises/pending/{level:int}", async (int level, VocabularyDb db) =>
        {
            if (level is not (2 or 3)) return Results.BadRequest();
            await db.Exercises.Where(e => e.Level == level && e.Answer == null).ExecuteDeleteAsync();
            return Results.NoContent();
        });
        api.MapPost("/exercises/{id:int}/hint", async (int id, VocabularyDb db) =>
            await db.Exercises.Where(e => e.Id == id && e.Answer == null)
                .ExecuteUpdateAsync(s => s.SetProperty(e => e.Hint, true)) == 1
                    ? Results.Ok(new { hint = true }) : Results.Conflict());
        api.MapGet("/exercises/preparation/{level:int}", (int level, SeriesWorker worker) => worker.State(level));
        api.MapDelete("/exercises/preparation/{level:int}", (int level, SeriesWorker worker) =>
        {
            worker.Cancel(level);
            return Results.NoContent();
        });
        api.MapPost("/exercises/prepare", async (Start input, VocabularyDb db, SeriesWorker worker) =>
        {
            if (!Valid(input) || input.Limit > 20 || input.GenerateFor != null) return Results.BadRequest();
            if (await db.Exercises.AnyAsync(e => e.Level == input.Level && e.Answer == null) || !worker.Begin(input)) return Results.Conflict();
            return Results.Ok(worker.State(input.Level));
        });
        api.MapPost("/exercises", async (Start input, VocabularyDb db, TutorQueue qwen, SeriesWorker worker, CancellationToken ct) =>
        {
            if (!Valid(input)) return Results.BadRequest();
            if (worker.State(input.Level).Running) return Results.Conflict();
            var (count, fallback) = await Create(input, db, qwen, null, ct);
            return Results.Ok(new { count, fallback });
        });
        api.MapPost("/exercises/{id:int}", async (int id, Submission input, VocabularyDb db, TimeProvider clock) =>
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            var e = await db.Exercises.FindAsync(id);
            if (e == null || e.Answer != null) return Results.Conflict();
            var w = await db.Words.SingleAsync(w => w.Id == e.WordId);
            var answer = input.Answer?.Trim() ?? "";
            if (answer.Length > 1000 || (answer.Length > 0 && e.Level == 2 && !e.Options.Contains(answer))) return Results.BadRequest();
            e.Answer = answer;
            e.Hint |= input.Hint;
            e.AnsweredAt = clock.GetUtcNow().UtcDateTime;
            e.Result = answer.Length == 0 ? "skipped" : Accepted(w).Contains(Key(answer)) ? "correct" :
                e.Level == 2 ? "wrongChoice" : "mismatch";
            await db.SaveChangesAsync();
            await tx.CommitAsync();
            return Results.Ok(e);
        });
    }
    static bool Valid(Start input) => input.Level is 2 or 3 && input.Limit is >= 1 and <= 100 && TutorQueue.Levels.Contains(input.Difficulty);
    internal static async Task<(int, bool)> Create(Start input, VocabularyDb db, TutorQueue qwen, Action<int, bool>? progress, CancellationToken ct)
    {
        var words = await db.Words.AsNoTracking().ToListAsync(ct);
        var candidates = words.Where(w => input.Groups is not { Length: > 0 } || input.Groups.Contains(w.GroupId));
        if (input.Mistakes)
        {
            var rows = await db.Exercises.Where(e => e.Level == input.Level && e.Result != null)
                .OrderByDescending(e => e.AnsweredAt).Select(e => new { e.WordId, e.Result, e.Hint }).ToListAsync(ct);
            var weak = rows.DistinctBy(e => e.WordId).Where(e => e.Result != "correct" || e.Hint).Select(e => e.WordId).ToHashSet();
            candidates = candidates.Where(w => weak.Contains(w.Id));
        }
        if (input.GenerateFor is int id) candidates = candidates.Where(w => w.Id == id);
        var batch = new List<ContextExercise>();
        bool fallback = false;
        var previous = await db.Exercises.AsNoTracking().Where(e => e.Level == input.Level).OrderByDescending(e => e.Id).Select(e => new { e.WordId, e.Sentence }).ToListAsync(ct);
        var history = previous.ToLookup(e => e.WordId, e => e.Sentence);
        candidates = candidates.Shuffle();
        if (input.Adaptive)
        {
            var scores = await Skills.Priorities(db, input.Level == 2 ? "choice" : "gap", DateTime.UtcNow, ct);
            candidates = candidates.OrderByDescending(w => scores.GetValueOrDefault(w.Id, 50));
        }
        foreach (var w in candidates)
        {
            ct.ThrowIfCancellationRequested();
            var seen = history[w.Id].Take(5).ToArray();
            var valid = Accepted(w);
            string? sentence = null;
            string[] distractors = [];
            if (input.GenerateFor != null || progress != null)
            {
                var generated = await qwen.Ask<Scenario>(
                    "Create one new everyday English sentence at the supplied CEFR level. Include term EXACTLY once unchanged, no blank. Avoid previous contexts. distractors: three distinct plausible but incorrect English substitutes of the same grammatical type. Do not include the term or synonyms.",
                    new { w.Term, w.Translation, input.Difficulty, avoid = seen },
                    r => r.Sentence is { Length: > 5 and <= 350 } && !r.Sentence.Contains('\n') &&
                        Mask(r.Sentence, w.Term) is string gap && !seen.Contains(gap, StringComparer.OrdinalIgnoreCase)
                        && r.Distractors is { Length: 3 } && r.Distractors.All(d => !string.IsNullOrWhiteSpace(d) && d.Length <= 250 && !valid.Contains(Key(d)))
                        && r.Distractors.DistinctBy(Key).Count() == 3, ct);
                if (generated != null)
                {
                    sentence = Mask(generated.Sentence, w.Term);
                    distractors = generated.Distractors;
                }
                fallback |= sentence == null;
            }
            bool ai = sentence != null;
            sentence ??= new[] { w.Example }.Concat((w.Notes?.Examples ?? "").Split('\n'))
                .Select(x => Mask(x.Trim(), w.Term)).Where(x => x != null).Distinct()
                .OrderBy(x => Array.IndexOf(seen, x) is int n && n >= 0 ? 10 - n : 0).FirstOrDefault();
            if (sentence == null) continue;
            var options = new List<string>();
            if (input.Level == 2)
            {

                options = (distractors.Length > 0 ? distractors.AsEnumerable() : words.Select(x => x.Term).DistinctBy(Key).Where(t => !valid.Contains(Key(t))).Shuffle().Take(3)).Append(w.Term).Shuffle().ToList();
                if (options.Count < 2) continue;
            }
            var exercise = new ContextExercise { Difficulty = ai ? input.Difficulty : null, WordId = w.Id, Level = input.Level, Sentence = sentence, Generated = ai, Options = options };
            batch.Add(exercise);
            if (progress != null)
            {
                if (!await db.Words.AnyAsync(x => x.Id == w.Id && x.Term == w.Term && x.Translation == w.Translation, ct)) { batch.Remove(exercise); continue; }
                db.Exercises.Add(exercise);
                await db.SaveChangesAsync(ct);
                progress(batch.Count, fallback);
            }
            if (batch.Count == input.Limit) break;
        }
        if (batch.Count > 0 && progress == null)
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            await db.Exercises.Where(e => e.Level == input.Level && e.Answer == null).ExecuteDeleteAsync(ct);
            db.Exercises.AddRange(batch);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        return (batch.Count, fallback);
    }
}

internal sealed class SeriesWorker(Backups backups, IServiceScopeFactory factory, TutorQueue qwen, ILogger<SeriesWorker> log) : BackgroundService
{
    public record Progress(bool Running = false, int Count = 0, bool Fallback = false, bool Error = false);
    readonly Channel<ExercisesApi.Start> jobs = Channel.CreateUnbounded<ExercisesApi.Start>();
    readonly Dictionary<int, Progress> states = [];
    readonly Dictionary<int, CancellationTokenSource> cancellation = [];
    public void Cancel(int level)
    {
        lock (states) if (cancellation.TryGetValue(level, out var cts)) cts.Cancel();
    }
    public Progress State(int level) { lock (states) return states.GetValueOrDefault(level) ?? new(); }
    public bool Begin(ExercisesApi.Start input)
    {
        lock (states)
        {
            if (cancellation.ContainsKey(input.Level)) return false;
            cancellation[input.Level] = new();
            states[input.Level] = new(true);
            return jobs.Writer.TryWrite(input);
        }
    }
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        await foreach (var input in jobs.Reader.ReadAllAsync(ct))
        {
            CancellationToken token;
            lock (states) token = cancellation[input.Level].Token;
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, ct);
            try
            {
                using var lease = backups.Lease();
                await using var scope = factory.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<VocabularyDb>();
                var (count, fallback) = await ExercisesApi.Create(input, db, qwen, (n, f) => { lock (states) states[input.Level] = new(true, n, f); }, linked.Token);
                lock (states) states[input.Level] = new(false, count, fallback);
            }
            catch (OperationCanceledException) when (linked.IsCancellationRequested)
            {
                lock (states) states[input.Level] = State(input.Level) with { Running = false };
            }
            catch (Exception ex)
            {
                log.LogWarning("Preparation stopped: {Type}", ex.GetType().Name);
                lock (states) states[input.Level] = State(input.Level) with { Running = false, Error = true };
            }
            finally
            {
                lock (states)
                {
                    cancellation[input.Level].Dispose();
                    cancellation.Remove(input.Level);
                }
            }
        }
    }
}

