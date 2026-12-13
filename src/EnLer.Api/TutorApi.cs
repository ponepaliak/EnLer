using System.Diagnostics;
using Microsoft.EntityFrameworkCore;

internal static class TutorApi
{
    internal record Lookup(string? Term);
    internal record Preferences(bool Enabled, double Temperature, int Timeout);
    static bool Ukrainian(string? text) => text is { Length: > 0 and <= 1500 } && text.Any(c => c is >= 'А' and <= 'я' or 'і' or 'є' or 'ї');
    static bool Short(string? text) => !string.IsNullOrWhiteSpace(text) && text.Length <= 500;
    static IResult Unavailable() => Results.Problem(statusCode: 503, detail: "Qwen4 не повернула придатної відповіді. Перевір налаштування AI.");

    public static void MapTutor(this RouteGroupBuilder api, bool phone)
    {
        MapExercisesAi(api);
        if (!phone) MapSettings(api);
    }

    static void MapSettings(RouteGroupBuilder api)
    {
        api.MapGet("/ai/settings", async (TutorQueue q, VocabularyDb db, CancellationToken ct) =>
        {
            var settings = await db.Preferences.AsNoTracking().SingleOrDefaultAsync(ct) ?? new AiSettings();
            var state = q.Allowed && settings.Enabled ? await q.Status(ct) : (Online: false, Listed: false);
            return Results.Ok(new { settings, model = TutorQueue.Model, q.Allowed, state.Online, state.Listed, q.Pending, cache = await db.Cache.CountAsync(ct) });
        });
        api.MapPut("/ai/settings", async (Preferences input, VocabularyDb db) =>
        {
            if (input.Temperature is < 0 or > 1.5 || input.Timeout is < 5 or > 300) return Results.BadRequest();
            var row = await db.Preferences.SingleOrDefaultAsync();
            if (row == null) { row = new AiSettings(); db.Preferences.Add(row); }
            row.Enabled = input.Enabled;
            row.Temperature = input.Temperature;
            row.Timeout = input.Timeout;
            await db.SaveChangesAsync();
            return Results.Ok(row);
        });
        api.MapPost("/ai/test", async (TutorQueue q, CancellationToken ct) =>
        {
            var watch = Stopwatch.StartNew();
            var test = await q.Ask<Probe>("Translate the English phrase into Ukrainian.", new { term = "learn a language" }, p => Ukrainian(p.Translation), ct, false);
            return test == null ? Unavailable() : Results.Ok(new { test.Translation, ms = watch.ElapsedMilliseconds });
        });
    }

    static void MapExercisesAi(RouteGroupBuilder api)
    {
        api.MapPost("/ai/lookup", async (Lookup input, TutorQueue q, CancellationToken ct) =>
        {
            if (input.Term?.Trim() is not { Length: > 0 and <= 250 } term) return Results.BadRequest();
            var draft = await q.Ask<Suggestion>(
                "Create a learner dictionary entry. translation, kind, explanation and mistakes in Ukrainian; synonyms in English. ipa pronunciation. cefr exactly A1,A2,B1,B2,C1 or C2. examples: 3 different short English sentences each containing the EXACT term once, no inflection. Explain a common error.",
                new { term }, s => Ukrainian(s.Translation) && Short(s.Translation) && Short(s.Ipa) && Short(s.Kind) && Short(s.Synonyms)
                    && TutorQueue.Levels.Contains(s.Cefr) && Ukrainian(s.Explanation) && Ukrainian(s.Mistakes)
                    && s.Examples is { Length: >= 3 and <= 5 } && s.Examples.Distinct().Count() == s.Examples.Length
                    && s.Examples.All(x => Short(x) && ExercisesApi.Mask(x, term) != null), ct);
            return draft == null ? Unavailable() : Results.Ok(draft);
        });
        api.MapPost("/exercises/{id:int}/assess", async (int id, TutorQueue q, VocabularyDb db, CancellationToken ct) =>
        {
            var item = await db.Exercises.FindAsync([id], ct);
            if (item == null || string.IsNullOrWhiteSpace(item.Answer)) return Results.BadRequest();
            if (item.Assessment != null) return Results.Ok(item);
            var w = await db.Words.SingleAsync(w => w.Id == item.WordId, ct);
            var result = await q.Ask<Assessment>(
                "Evaluate the learner's answer inserted at ___ in the English sentence. Judge grammar, context and naturalness independently of whether it uses the target. A valid synonym is correct, target false. target true only if target phrase itself is used. category MUST be one of Correct, Alternative, WrongLexeme, WrongForm, CollocationError, GrammarError. explanation: concise Ukrainian feedback about this answer. correction: full correct English sentence.",
                new { target = w.Term, item.Sentence, item.Answer },
                a => a.Category is "Correct" or "Alternative" or "WrongLexeme" or "WrongForm" or "CollocationError" or "GrammarError"
                    && Ukrainian(a.Explanation) && Short(a.Correction) && !a.Correction.Contains("___"), ct);
            if (result == null) return Unavailable();
            bool target = ExercisesApi.Key(item.Answer) == ExercisesApi.Key(w.Term);
            bool fits = result.Grammar && result.Context && result.Natural;
            item.Assessment = result with
            {
                Target = target,
                Category = fits ? (target ? "Correct" : "Alternative") :
                result.Category is "Correct" or "Alternative" ? "WrongLexeme" : result.Category
            };
            await db.SaveChangesAsync(ct);
            return Results.Ok(item);
        });
        api.MapPost("/exercises/{id:int}/dispute", async (int id, VocabularyDb db) =>
        {
            var item = await db.Exercises.FindAsync(id);
            if (item?.Assessment == null) return Results.BadRequest();
            item.Disputed = !item.Disputed;
            await db.SaveChangesAsync();
            return Results.Ok(item);
        });
    }
}
