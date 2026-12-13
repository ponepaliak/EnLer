using Microsoft.EntityFrameworkCore;

internal record SessionInput(int[]? Groups, int Limit, bool Reverse, bool Practice, bool Adaptive = false);

internal static class SessionEndpoints
{
    public static void MapSessions(this RouteGroupBuilder api)
    {
        api.MapGet("/session", async (VocabularyDb db) =>
            Results.Ok(new { session = await db.Sessions.AsNoTracking().SingleOrDefaultAsync() }));

        api.MapPost("/session", async (SessionInput input, VocabularyDb db, TimeProvider clock, CancellationToken ct) =>
        {
            if (input.Limit is < 1 or > 500) return Results.BadRequest();
            await using var tx = await db.Database.BeginTransactionAsync();
            if (await db.Sessions.AnyAsync()) return Results.Conflict();
            var query = db.Words.AsNoTracking();
            if (input.Groups is { Length: > 0 } groups)
                query = query.Where(w => groups.Contains(w.GroupId));
            var now = clock.GetUtcNow().UtcDateTime;
            if (!input.Practice)
                query = query.Where(w => input.Reverse ? w.ReverseDueAt <= now : w.DueAt <= now);
            List<int> ids;
            if (input.Adaptive)
            {
                var scores = await Skills.Priorities(db, input.Reverse ? "uaEn" : "enUa", now, ct);
                ids = (await query.Select(w => w.Id).ToListAsync()).Shuffle()
                    .OrderByDescending(id => scores.GetValueOrDefault(id, 50)).Take(input.Limit).ToList();
            }
            else ids = await query.OrderBy(w => EF.Functions.Random()).Take(input.Limit).Select(w => w.Id).ToListAsync();
            if (ids.Count == 0) return Results.BadRequest();
            var session = new StudySession { Practice = input.Practice, Reverse = input.Reverse, Remaining = ids };
            db.Sessions.Add(session);
            await db.SaveChangesAsync();
            await tx.CommitAsync();
            return Results.Ok(session);
        });

        api.MapDelete("/session/{token:guid}", async (Guid token, VocabularyDb db) =>
            await db.Sessions.Where(s => s.Token == token).ExecuteDeleteAsync() == 1
                ? Results.NoContent() : Results.Conflict());
    }
}
