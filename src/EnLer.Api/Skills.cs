using Microsoft.EntityFrameworkCore;

internal static class Skills
{
    internal record Profile(int WordId, string Skill, int Attempts, int Independent, int Hints, DateTime Last, int Priority);
    private record Sample(int WordId, string Skill, DateTime At, double Credit, bool Hint = false);

    // Unseen skills start midway between a recent failure and a confident answer.
    internal static async Task<Dictionary<int,int>> Priorities(VocabularyDb db, string skill, DateTime now, CancellationToken ct)
        => (await Read(db, now, ct, skill)).ToDictionary(p => p.WordId, p => p.Priority);

    internal static async Task<List<Profile>> Read(VocabularyDb db, DateTime now, CancellationToken ct, string? skill = null)
    {
        List<Sample> samples = [];
        if (skill is null or "enUa" or "uaEn")
        {
            var reviews = db.Reviews.Where(r => r.Reverse != null);
            if (skill != null) reviews = reviews.Where(r => r.Reverse == (skill == "uaEn"));
            foreach (var r in await reviews.AsNoTracking().ToListAsync(ct))
                samples.Add(new(r.WordId, r.Reverse == true ? "uaEn" : "enUa", r.ReviewedAt,
                    r.Rating switch { 1 => 0, 2 => .35, _ => 1 }));
        }
        if (skill is null or "choice" or "gap")
        {
            var exercises = db.Exercises.Where(e => e.AnsweredAt != null && e.Result != null);
            if (skill != null) exercises = exercises.Where(e => e.Level == (skill == "choice" ? 2 : 3));
            foreach (var e in await exercises.Select(e => new { e.WordId, e.Level, e.AnsweredAt, e.Result, e.Hint, e.Assessment, e.Disputed }).ToListAsync(ct))
            {
                var correct = e.Result == "correct";
                if (!e.Disputed && e.Assessment is {} a)
                    correct = a.Target && a.Context && a.Grammar;
                samples.Add(new(e.WordId, e.Level == 2 ? "choice" : "gap", e.AnsweredAt!.Value, correct ? 1 : 0, e.Hint));
            }
        }
        if (skill is null or "writing")
        {
            var rows = from a in db.Writing
                       from t in a.Targets
                       join w in db.Words on t.WordId equals w.Id
                       where a.Submitted != null
                       select new { t.WordId, a.Submitted, a.Disputed, t.Verdict, t.Hint, t.SelfCheck };
            foreach (var t in await rows.ToListAsync(ct))
            {
                bool? ok = !t.Disputed && t.Verdict != null ? t.Verdict == "Correct" : t.SelfCheck;
                if (ok.HasValue) samples.Add(new(t.WordId, "writing", t.Submitted!.Value, ok.Value ? 1 : 0, t.Hint));
            }
        }
        return samples.GroupBy(s => (s.WordId, s.Skill)).Select(g =>
        {
            var last = g.Max(s => s.At);
            double weight = 0, credit = 0;
            foreach (var s in g)
            {
                var factor = Math.Pow(.5, (last - s.At).TotalDays / 14);
                weight += factor;
                credit += factor * s.Credit * (s.Hint ? .3 : 1);
            }
            var freshness = Math.Pow(.5, Math.Max(0, (now - last).TotalDays) / 30);
            return new Profile(g.Key.WordId, g.Key.Skill, g.Count(), g.Count(s => s.Credit == 1 && !s.Hint),
                g.Count(s => s.Hint), DateTime.SpecifyKind(last, DateTimeKind.Utc),
                (int)Math.Round(100 * (1 - freshness * credit / weight)));
        }).OrderByDescending(p => p.Priority).ThenBy(p => p.Last).ToList();
    }
}
