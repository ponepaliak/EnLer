using Microsoft.Data.Sqlite;


internal sealed class Backups(string path) : BackgroundService
{
    readonly string folder = path + ".backups";
    readonly object sync = new();
    readonly string gate = path + ".lock";

    // Shared leases cover requests in either host. Recovery requires exclusive access.
    public FileStream Lease(bool exclusive = false) => new(gate, FileMode.OpenOrCreate,
        FileAccess.ReadWrite, exclusive ? FileShare.None : FileShare.ReadWrite);

    static SqliteConnection Open(string file, SqliteOpenMode mode)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
            { DataSource = file, Mode = mode, Pooling = false, DefaultTimeout = 5 }.ToString());
        connection.Open();
        return connection;
    }

    static string Scalar(SqliteConnection db, string sql)
    {
        using var command = db.CreateCommand();
        command.CommandText = sql;
        return command.ExecuteScalar()?.ToString() ?? "";
    }

    static void Check(SqliteConnection db)
    {
        Scalar(db, "PRAGMA trusted_schema=OFF");
        if (Scalar(db, "PRAGMA integrity_check") != "ok" || Scalar(db,"PRAGMA foreign_key_check") != "")
            throw new InvalidDataException();
    }

    static string Schema(SqliteConnection db) => Scalar(db,
        "SELECT group_concat(sql, char(10)) FROM (SELECT sql FROM sqlite_schema WHERE sql IS NOT NULL ORDER BY type,name)");

    static string Migrations(SqliteConnection db) => Scalar(db,
        "SELECT group_concat(MigrationId) FROM (SELECT MigrationId FROM __EFMigrationsHistory ORDER BY MigrationId)");

    IEnumerable<FileInfo> Files() => new DirectoryInfo(folder).EnumerateFiles("*.db")
        .OrderByDescending(f => f.CreationTimeUtc);

    public string Save(string kind)
    {
        lock (sync)
        {
            Directory.CreateDirectory(folder);
            var name = $"{kind}-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.db";
            var file = Path.Combine(folder, name);
            var temp = file + ".tmp";
            try
            {
                using (var source = Open(path, SqliteOpenMode.ReadOnly))
                using (var target = Open(temp, SqliteOpenMode.ReadWriteCreate))
                {
                    source.BackupDatabase(target);
                    Scalar(target, "PRAGMA journal_mode=DELETE");
                    Check(target);
                }
                File.Move(temp, file);
                return name;
            }
            finally { File.Delete(temp); }
        }
    }

    public void Daily()
    {
        using var lease = Lease();
        Directory.CreateDirectory(folder);
        var today = $"daily-{DateTime.UtcNow:yyyyMMdd}-";
        if (Files().Any(f => f.Name.StartsWith(today))) return;
        Save("daily");
        foreach (var old in Files().Where(f => f.Name.StartsWith("daily-")).Skip(14)) old.Delete();
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try { Daily(); }
            catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException or InvalidDataException)
            { Console.Error.WriteLine($"Backup failed: {e.Message}"); }
        }
    }

    public async Task Guard(HttpContext context, RequestDelegate next)
    {
        if (!context.Request.Path.StartsWithSegments("/api")) { await next(context); return; }
        var recovery = context.Request.Path.Equals("/api/backups/restore", StringComparison.OrdinalIgnoreCase)
            || context.Request.Path.Equals("/api/backups/restore/", StringComparison.OrdinalIgnoreCase);
        FileStream lease;
        try { lease = Lease(recovery); }
        catch (IOException) { context.Response.StatusCode = 409; return; }
        using (lease)
        {
            if (recovery) context.Items[this] = true;
            await next(context);
        }
    }

    public void Map(RouteGroupBuilder api)
    {
        api.MapGet("/backups", () => Files().Select(f => new { f.Name, f.Length, created = f.CreationTimeUtc }).ToArray());
        api.MapGet("/backups/{name}", (string name) => Files().FirstOrDefault(f => f.Name == name) is {} file
            ? Results.File(file.FullName, "application/octet-stream", file.Name) : Results.NotFound());
        api.MapPost("/backups", (HttpRequest request) => request.Headers["X-Enler"] == "backup"
            ? Results.Ok(new { name = Save("manual") }) : Results.BadRequest());
        api.MapPost("/backups/restore", Restore).WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(268435456));
    }

    async Task<IResult> Restore(HttpContext context, SeriesWorker worker, TutorQueue tutor)
    {
        var request = context.Request;
        if (!context.Items.ContainsKey(this) || request.Headers["X-Enler"] != "restore") return Results.BadRequest();
        if (worker.State(2).Running || worker.State(3).Running || tutor.Pending != 0) return Results.Conflict();
        var temp = Path.Combine(folder, $"{Guid.NewGuid():N}.upload");
        try
        {
            string file;
            if (request.Query.TryGetValue("name", out var name))
            {
                var found = Files().FirstOrDefault(f => f.Name == name.ToString());
                if (found == null) return Results.NotFound();
                file = found.FullName;
            }
            else
            {
                if (request.ContentLength is not (> 0 and <= 268435456)) return Results.BadRequest();
                await using var output = File.Create(temp);
                await request.Body.CopyToAsync(output, context.RequestAborted);
                file = temp;
            }
            using var source = Open(file, SqliteOpenMode.ReadOnly);
            Check(source);
            SqliteConnection.ClearAllPools();
            // Refuse replacement if another process still has this database open.
            using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
            using var current = Open(path, SqliteOpenMode.ReadWrite);
            if (Schema(source) != Schema(current) || Migrations(source) != Migrations(current)) return Results.BadRequest();
            var safety = Save("before-restore");
            source.BackupDatabase(current);
            return Results.Ok(new { safety });
        }
        catch (IOException) { return Results.Conflict(); }
        catch (Exception e) when (e is SqliteException or InvalidDataException) { return Results.BadRequest(); }
        finally { File.Delete(temp); }
    }
}
