using Microsoft.EntityFrameworkCore;

internal static class WritingApi
{
    internal record Plan(int Count, int[]? Groups, bool Ai, int? Retry, bool Adaptive = false);
    internal record Draft(string? Text, int[]? Hints);
    internal record Self(int TargetId, bool Correct);
    internal record Selection(string Situation, string[] Ids);
    internal record Evaluation(bool Grammar, bool Natural, bool Context, string Feedback, string Correction,
        string[] Verdicts, string[] Notes);
    static readonly string[] Categories = ["Correct", "Missing", "WrongForm", "WrongLexeme", "CollocationError", "GrammarError"];
    static bool Ukrainian(string? text) => text is { Length: > 3 and <= 1500 } && text.Any(c => c is >= 'А' and <= 'я' or 'і' or 'є' or 'ї');
    static IQueryable<WritingAttempt> Rows(VocabularyDb db) => db.Writing.Include(a => a.Targets.OrderBy(t => t.Id));
    static string Key(Word w) => ExercisesApi.Key(w.Term);
    static bool Fits(List<Word> words, int n) => words.Count == n && words.Select(Key).Distinct().Count() == n
        && words.Select(w => w.GroupId).Distinct().Count() >= 2;

    public static void MapWriting(this RouteGroupBuilder api)
    {
        var route = api.MapGroup("/writing");
        route.MapGet("", (VocabularyDb db) => Rows(db).AsNoTracking().OrderByDescending(a => a.Id).ToListAsync());
        route.MapPost("", Create);
        route.MapDelete("/{id:int}", async (int id, VocabularyDb db) =>
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            var pending = await Rows(db).SingleOrDefaultAsync(a => a.Id == id && a.Answer == null);
            if (pending == null) return Results.Conflict();
            db.RemoveRange(pending.Targets);
            db.Writing.Remove(pending);
            await db.SaveChangesAsync();
            await tx.CommitAsync();
            return Results.NoContent();
        });
        route.MapPost("/{id:int}/submit", async (int id, Draft draft, VocabularyDb db, TimeProvider clock) =>
        {
            if (draft.Text?.Trim() is not { Length: > 0 and <= 2000 } text || !text.Any(char.IsAsciiLetter)) return Results.BadRequest();
            await using var tx = await db.Database.BeginTransactionAsync();
            var row = await Rows(db).SingleOrDefaultAsync(a => a.Id == id);
            if (row == null || row.Answer != null) return Results.Conflict();
            row.Answer = text;
            row.Submitted = clock.GetUtcNow().UtcDateTime;
            foreach (var target in row.Targets) target.Hint = draft.Hints?.Contains(target.Id) == true;
            await db.SaveChangesAsync();
            await tx.CommitAsync();
            return Results.Ok(row);
        });
        route.MapPost("/{id:int}/self", async (int id, Self check, VocabularyDb db) =>
        {
            var row = await Rows(db).SingleOrDefaultAsync(a => a.Id == id && a.Answer != null);
            var item = row?.Targets.FirstOrDefault(t => t.Id == check.TargetId);
            if (item == null) return Results.BadRequest();
            item.SelfCheck = check.Correct;
            await db.SaveChangesAsync();
            return Results.Ok(row);
        });
        route.MapPost("/{id:int}/assess", Assess);
        route.MapPost("/{id:int}/dispute", async (int id, VocabularyDb db) =>
        {
            var row = await Rows(db).SingleOrDefaultAsync(a => a.Id == id && a.Feedback != null);
            if (row == null) return Results.BadRequest();
            row.Disputed = !row.Disputed;
            await db.SaveChangesAsync();
            return Results.Ok(row);
        });
    }

    static async Task<IResult> Create(Plan input, VocabularyDb db, TutorQueue q, CancellationToken ct)
    {
        if (input.Count is < 2 or > 4) return Results.BadRequest();
        var groups = await db.Groups.AsNoTracking().ToDictionaryAsync(g => g.Id, g => g.Name, ct);
        var words = await db.Words.AsNoTracking().ToListAsync(ct);
        var history = await Rows(db).AsNoTracking().OrderByDescending(a => a.Id).ToListAsync(ct);
        if (history.Any(a => a.Answer == null)) return Results.Conflict();
        var row = new WritingAttempt();
        List<Word> chosen = [];
        if (input.Retry is int retry)
        {
            var old = history.FirstOrDefault(a => a.Id == retry);
            if (old == null) return Results.NotFound();
            chosen = words.Where(w => old.Targets.Any(t => t.WordId == w.Id)).ToList();
            if (!Fits(chosen, old.Targets.Count)) return Results.BadRequest();
            row.Situation = old.Situation;
            row.Planned = old.Planned;
        }
        else
        {
            var now = DateTime.UtcNow;
            var scores = input.Adaptive ? await Skills.Priorities(db, "writing", now, ct) : null;
            var last = history.SelectMany(a => a.Targets.Select(t => (a, t))).DistinctBy(x => x.t.WordId).ToDictionary(x => x.t.WordId);
            var context = await db.Exercises.AsNoTracking().Where(x => x.Result != null).OrderByDescending(x => x.Id)
                .Select(x => new { x.WordId, x.Result, x.Hint }).ToListAsync(ct);
            var missed = context.DistinctBy(x => x.WordId).Where(x => x.Result != "correct" || x.Hint).Select(x => x.WordId).ToHashSet();
            double Rank(Word w)
            {
                if (scores != null) return scores.GetValueOrDefault(w.Id, 50) + Random.Shared.NextDouble();
                var score = Random.Shared.NextDouble() * 2 + (missed.Contains(w.Id) ? 2 : 0) + (w.ReverseDueAt <= now ? 1 : 0);
                if (!last.TryGetValue(w.Id, out var prior)) return score + 1;
                bool? correct = prior.a.Disputed || prior.t.Verdict == null ? prior.t.SelfCheck : prior.t.Verdict == "Correct";
                if (correct == false || prior.t.Hint) score += 3;
                if (prior.a.Id == history.First().Id) score -= 2;
                return score;
            }
            var pool = words.Where(w => input.Groups is not { Length: > 0 } || input.Groups.Contains(w.GroupId)).OrderByDescending(Rank).ToList();
            if (pool.Select(Key).Distinct().Count() < input.Count || pool.Select(w => w.GroupId).Distinct().Count() < 2) return Results.BadRequest();
            // Pick from different groups first, then reuse a group only when needed.
            foreach (var first in pool)
            {
                chosen = [first];
                while (chosen.Count < input.Count)
                {
                    var next = pool.Where(w => chosen.All(v => Key(v) != Key(w)))
                        .OrderBy(w => chosen.Any(v => v.GroupId == w.GroupId)).FirstOrDefault();
                    if (next == null) break;
                    chosen.Add(next);
                }
                if (Fits(chosen, input.Count)) break;
            }
            if (!Fits(chosen, input.Count)) return Results.BadRequest();
            if (input.Ai)
            {
                var options = chosen.Concat(input.Adaptive ? chosen : pool).DistinctBy(w => w.Id).Take(16).ToArray();
                List<Word> Resolve(Selection s) => s.Ids.Select(id => options.FirstOrDefault(w => w.Id.ToString() == id)).OfType<Word>().ToList();
                var result = await q.Ask<Selection>(
                    "Choose exactly count compatible English expressions from at least TWO different groupId values, with distinct terms, for one natural English sentence. Prefer earlier candidates. ids: array of their numeric IDs as strings. situation: short scenario in Ukrainian only, no English or solution. For 4 expressions allow two linked sentences.",
                    new { input.Count, options = options.Select(w => new { w.Id, w.GroupId, w.Term, w.Translation }) },
                    s => Ukrainian(s.Situation) && !s.Situation.Any(char.IsAsciiLetter) && s.Ids is not null && s.Ids.Length == input.Count && Fits(Resolve(s), input.Count), ct);
                if (result != null) { chosen = Resolve(result); row.Situation = result.Situation; row.Planned = true; }
            }
        }
        row.Targets = chosen.Select(w => new WritingTarget
        {
            WordId = w.Id,
            Term = w.Term,
            Translation = w.Translation,
            Group = groups[w.GroupId],
            Example = w.Example
        }).ToList();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (await db.Writing.AnyAsync(a => a.Answer == null, ct)) return Results.Conflict();
        db.Writing.Add(row);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Results.Ok(row);
    }

    static async Task<IResult> Assess(int id, VocabularyDb db, TutorQueue q, CancellationToken ct)
    {
        var row = await Rows(db).SingleOrDefaultAsync(a => a.Id == id, ct);
        if (row?.Answer == null) return Results.BadRequest();
        if (row.Feedback != null) return Results.Ok(row);
        int n = row.Targets.Count;
        var result = await q.Ask<Evaluation>(
            "Assess the learner's English answer against the optional situation and ordered target expressions. Accept natural inflection, tense, pronouns and changes of person. A synonym does not prove target recall. Allow two linked sentences. grammar, natural, context are independent overall judgments. verdicts and notes: exactly one entry per target IN INPUT ORDER. Each verdict must be Correct, Missing, WrongForm, WrongLexeme, CollocationError or GrammarError. Each note: concise Ukrainian explanation citing the phrase. feedback: brief Ukrainian guidance. correction: full natural English model answer using the targets. Never count a target appearing only in the task or correction.",
            new { row.Answer, row.Situation, targets = row.Targets.Select(t => new { t.Term, t.Translation }) },
            r => Ukrainian(r.Feedback) && r.Correction is { Length: > 3 and <= 2500 } && r.Correction.Any(char.IsAsciiLetter)
                && r.Verdicts?.Length == n && r.Notes?.Length == n && r.Verdicts.All(v => Categories.Contains(v)) && r.Notes.All(Ukrainian), ct);
        if (result == null) return Results.StatusCode(503);
        row.Feedback = result.Feedback; row.Correction = result.Correction;
        row.Grammar = result.Grammar; row.Natural = result.Natural; row.Context = result.Context;
        for (int i = 0; i < n; i++) { row.Targets[i].Verdict = result.Verdicts[i]; row.Targets[i].Note = result.Notes[i]; }
        await db.SaveChangesAsync(ct);
        return Results.Ok(row);
    }
}
