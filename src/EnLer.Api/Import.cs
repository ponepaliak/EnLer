using Microsoft.EntityFrameworkCore;

internal static class VocabularyImport
{
    internal record Batch(int GroupId, Item?[]? Items);
    internal record Item(string? Term, string? Translation, string? Example);

    public static void MapImport(this RouteGroupBuilder api)
    {
        api.MapPost("/import", async (Batch batch, VocabularyDb db, TimeProvider clock) =>
        {
            if (batch.Items is not { Length: > 0 and <= 200 } ||
                !await db.Groups.AnyAsync(g => g.Id == batch.GroupId))
                return Results.BadRequest();

            var now = clock.GetUtcNow().UtcDateTime;
            foreach (var item in batch.Items)
            {
                if (item?.Term?.Trim() is not { Length: > 0 and <= 250 } term ||
                    item.Translation?.Trim() is not { Length: > 0 and <= 500 } translation ||
                    item.Example?.Length > 2000)
                    return Results.BadRequest();

                db.Words.Add(new Word {
                    GroupId = batch.GroupId, Term = term, TermKey = term.Normalize().ToUpperInvariant(),
                    Translation = translation, Example = item.Example?.Trim() ?? "", DueAt = now
                });
            }
            // SaveChanges commits the entire batch or rolls back on a unique constraint.
            await db.SaveChangesAsync();
            return Results.Ok(new { imported = batch.Items.Length });
        });
    }
}
