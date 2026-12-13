using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
var app = await EnlerHost.BuildAsync(builder);
await app.RunAsync();

public static class EnlerHost
{
    public static async Task<WebApplication> BuildAsync(WebApplicationBuilder builder)
    {
        var connection = new SqliteConnectionStringBuilder(builder.Configuration.GetConnectionString("DefaultConnection")
            ?? $"Data Source={Path.Combine(builder.Environment.ContentRootPath, "enler.db")}")
        { ForeignKeys = true };
        var backups = new Backups(Path.GetFullPath(connection.DataSource));
        builder.Services.AddSingleton(backups);
        builder.Services.AddHostedService(sp => sp.GetRequiredService<Backups>());
        builder.Services.AddDbContext<VocabularyDb>(options => options.UseSqlite(connection.ToString()));
        builder.Services.AddSingleton<ISrsScheduler, BasicScheduler>();
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton<TutorQueue>();
        builder.Services.AddSingleton<SeriesWorker>();
        builder.Services.AddHostedService(sp => sp.GetRequiredService<SeriesWorker>());
        builder.Services.AddHostedService(sp => sp.GetRequiredService<TutorQueue>());
        builder.Services.AddHttpClient("qwen", client =>
        {
            client.BaseAddress = new Uri("http://127.0.0.1:1234/v1/");
            client.Timeout = Timeout.InfiniteTimeSpan;
        }).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false });
        builder.Services.AddSingleton(sp => new MobileServer(sp, connection.ToString(), backups));
        builder.Services.AddHostedService(sp => sp.GetRequiredService<MobileServer>());
        var app = builder.Build();
        using (backups.Lease())
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<VocabularyDb>();
            if (File.Exists(connection.DataSource) && new FileInfo(connection.DataSource).Length > 0 &&
                (await db.Database.GetPendingMigrationsAsync()).Any())
                backups.Save("before-migration");
            await db.Database.MigrateAsync();
            backups.Daily();
        }
        var mobile = app.Services.GetRequiredService<MobileServer>();
        mobile.MapControl(app);
        MapClient(app, backups, false);
        return app;
    }

    internal static void MapClient(WebApplication app, Backups backups, bool phone)
    {
        app.Use(backups.Guard);
        app.MapGet("/client.js", () => Results.Text(phone ? "window.enlerPhone=true;" : "", "text/javascript"));

        app.UseDefaultFiles();
        app.UseStaticFiles();
        var api = app.MapGroup("/api");
        api.AddEndpointFilter(async (context, next) =>
        {
            try { return await next(context); }
            catch (DbUpdateException ex) when (ex.InnerException is SqliteException { SqliteErrorCode: 19 })
            {
                return Results.Conflict(new { message = "Перевірте, чи немає дубліката і чи група порожня перед видаленням." });
            }
        });

        api.MapGet("/groups", (VocabularyDb db) => db.Groups.AsNoTracking().OrderBy(g => g.Id).ToListAsync());
        api.MapPost("/groups", (GroupInput input, VocabularyDb db) => SaveGroup(null, input, db));
        api.MapPut("/groups/{id:int}", (int id, GroupInput input, VocabularyDb db) => SaveGroup(id, input, db));
        api.MapDelete("/groups/{id:int}", async (int id, VocabularyDb db) =>
        {
            var group = await db.Groups.FindAsync(id);
            if (group is null) return Results.NotFound();
            if (await db.Words.AnyAsync(w => w.GroupId == id))
                return Results.Conflict(new { message = "Спочатку перемістіть або видаліть слова групи." });
            db.Groups.Remove(group);
            await db.SaveChangesAsync();
            return Results.NoContent();
        });

        api.MapGet("/words", (VocabularyDb db) => db.Words.AsNoTracking().OrderBy(w => w.Id).ToListAsync());
        api.MapPost("/words", (WordInput input, VocabularyDb db) => SaveWord(null, input, db));
        api.MapPut("/words/{id:int}", (int id, WordInput input, VocabularyDb db) => SaveWord(id, input, db));
        api.MapDelete("/words/{id:int}", async (int id, VocabularyDb db) =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            var word = await db.Words.FindAsync(id);
            if (word is null) return Results.NotFound();
            var session = await db.Sessions.FindAsync(1);
            if (session != null && session.Remaining.Remove(id) && session.Remaining.Count == 0)
                db.Sessions.Remove(session);
            db.Words.Remove(word);
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
            return Results.NoContent();
        });

        api.MapGet("/reviews", (VocabularyDb db) => db.Reviews.AsNoTracking().OrderByDescending(r => r.Id).ToListAsync());
        api.MapPost("/reviews", async (ReviewInput input, VocabularyDb db, TimeProvider clock, ISrsScheduler scheduler) =>
        {
            if (input.Rating is < 1 or > 4)
                return Results.BadRequest(new { message = "Оцінка має бути від 1 до 4." });

            await using var transaction = await db.Database.BeginTransactionAsync();
            var word = await db.Words.FindAsync(input.WordId);
            if (word is null) return Results.NotFound();
            var now = clock.GetUtcNow().UtcDateTime;
            var session = await db.Sessions.FindAsync(1);
            if (session?.Token != input.Token) return Results.Conflict();
            if (session != null)
            {
                if (session.Remaining[0] != word.Id) return Results.Conflict();
                session.Remaining.RemoveAt(0);
                session.Completed++;
                if (session.Remaining.Count == 0) db.Sessions.Remove(session);
            }
            bool reverse = session?.Reverse ?? input.Reverse;
            bool practice = session?.Practice ?? false;
            if (!practice)
            {
                if (reverse)
                    (word.ReverseIntervalDays, word.ReverseDueAt) = scheduler.Schedule(word.ReverseIntervalDays, input.Rating, now);
                else
                    (word.IntervalDays, word.DueAt) = scheduler.Schedule(word.IntervalDays, input.Rating, now);
            }
            var review = new Review
            {
                WordId = word.Id,
                Rating = input.Rating,
                ReviewedAt = now,
                Reverse = reverse,
                Practice = practice,
                NextDueAt = reverse ? word.ReverseDueAt : word.DueAt
            };
            db.Reviews.Add(review);
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
            return Results.Created("/api/reviews", review);
        });

        if (!phone) backups.Map(api);
        api.MapImport();
        api.MapSessions();
        api.MapGet("/skills", (VocabularyDb db, TimeProvider clock, CancellationToken ct) => Skills.Read(db, clock.GetUtcNow().UtcDateTime, ct));
        api.MapExercises();
        api.MapTutor(phone);
        api.MapWriting();
        app.MapFallback("/api/{**path}", () => Results.NotFound());
        app.MapFallbackToFile("index.html");
    }


    static async Task<IResult> SaveGroup(int? id, GroupInput input, VocabularyDb db)
    {
        if (string.IsNullOrWhiteSpace(input.Name) || input.Name.Trim().Length > 100)
            return Results.BadRequest(new { message = "Назва групи має містити від 1 до 100 символів." });
        var group = id is null ? new Group { Name = "" } : await db.Groups.FindAsync(id.Value);
        if (group is null) return Results.NotFound();
        group.Name = input.Name.Trim();
        group.NameKey = group.Name.Normalize().ToUpperInvariant();
        if (id is null) db.Groups.Add(group);
        await db.SaveChangesAsync();
        return id is null ? Results.Created($"/api/groups/{group.Id}", group) : Results.Ok(group);
    }

    static async Task<IResult> SaveWord(int? id, WordInput input, VocabularyDb db)
    {
        if (string.IsNullOrWhiteSpace(input.Term) || string.IsNullOrWhiteSpace(input.Translation)
            || input.Term.Trim().Length > 250 || input.Translation.Trim().Length > 500 || input.Example?.Length > 2000)
            return Results.BadRequest(new { message = "Перевірте слово (до 250 символів), переклад (до 500) та приклад (до 2000)." });
        if (!await db.Groups.AnyAsync(g => g.Id == input.GroupId))
            return Results.BadRequest(new { message = "Виберіть наявну групу." });
        var word = id is null ? new Word { Term = "", Translation = "", DueAt = DateTime.UtcNow }
            : await db.Words.FindAsync(id.Value);
        if (word is null) return Results.NotFound();
        if (input.Alternatives?.Length > 1000) return Results.BadRequest();
        if (input.Notes is { } notes)
        {
            if (new[] { notes.Ipa, notes.Cefr, notes.Kind, notes.Explanation, notes.Synonyms, notes.Mistakes, notes.Examples }.Any(x => x == null || x.Length > 3000)) return Results.BadRequest();
            word.Notes = notes;
        }
        word.Alternatives = input.Alternatives?.Trim() ?? word.Alternatives;
        if (id != null)
            db.Exercises.RemoveRange(await db.Exercises.Where(e => e.WordId == id && e.Answer == null).ToListAsync());
        word.GroupId = input.GroupId;
        word.Term = input.Term.Trim();
        word.TermKey = word.Term.Normalize().ToUpperInvariant();
        word.Translation = input.Translation.Trim();
        word.Example = input.Example?.Trim() ?? "";
        if (id is null) db.Words.Add(word);
        await db.SaveChangesAsync();
        return id is null ? Results.Created($"/api/words/{word.Id}", word) : Results.Ok(word);
    }
}

record GroupInput(string? Name);
record WordInput(int GroupId, string? Term, string? Translation, string? Example, string? Alternatives = null, LexicalNotes? Notes = null);
record ReviewInput(int WordId, int Rating, Guid? Token = null, bool Reverse = false);
