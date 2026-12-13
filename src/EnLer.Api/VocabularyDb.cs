using Microsoft.EntityFrameworkCore;
using System.Text.Json.Serialization;
using System.Text.Json;

public sealed class AiSettings
{
    public int Id { get; set; } = 1;
    public bool Enabled { get; set; } = true;
    public double Temperature { get; set; } = 0.55;
    public int Timeout { get; set; } = 90;
}

public sealed class AiCache
{
    public required string Id { get; set; }
    public required string Content { get; set; }
    public DateTime CreatedAt { get; set; }
}

public record LexicalNotes(string Ipa, string Cefr, string Kind, string Explanation, string Synonyms, string Mistakes, string Examples);
public record Assessment(bool Grammar, bool Context, bool Natural, bool Target, string Category, string Explanation, string Correction);

public sealed class Group
{
    public int Id { get; set; }
    public required string Name { get; set; }
    [JsonIgnore] public string NameKey { get; set; } = "";
}

public sealed class Word
{
    public int Id { get; set; }
    public int GroupId { get; set; }
    public required string Term { get; set; }
    [JsonIgnore] public string TermKey { get; set; } = "";
    public required string Translation { get; set; }
    public string Example { get; set; } = "";
    public string Alternatives { get; set; } = "";
    public LexicalNotes? Notes { get; set; }
    public DateTime DueAt { get; set; }
    public int IntervalDays { get; set; }
    public DateTime ReverseDueAt { get; set; } = DateTime.UnixEpoch;
    public int ReverseIntervalDays { get; set; }
}

public sealed class ContextExercise
{
    public int Id { get; set; }
    public int WordId { get; set; }
    public int Level { get; set; }
    public required string Sentence { get; set; }
    public List<string> Options { get; set; } = [];
    public bool Generated { get; set; }
    public bool Hint { get; set; }
    public string? Answer { get; set; }
    public string? Result { get; set; }
    public DateTime? AnsweredAt { get; set; }
    public Assessment? Assessment { get; set; }
    public bool Disputed { get; set; }
    public string? Difficulty { get; set; }
}

public sealed class StudySession
{
    public int Id { get; set; } = 1;
    public Guid Token { get; set; } = Guid.NewGuid();
    public bool Reverse { get; set; }
    public bool Practice { get; set; }
    public int Completed { get; set; }
    public List<int> Remaining { get; set; } = [];
}

public sealed class Review
{
    public bool? Reverse { get; set; }
    public bool Practice { get; set; }
    public int Id { get; set; }
    public int WordId { get; set; }
    public int Rating { get; set; }
    public DateTime ReviewedAt { get; set; }
    public DateTime NextDueAt { get; set; }
}

public sealed class VocabularyDb(DbContextOptions<VocabularyDb> options) : DbContext(options)
{
    public DbSet<WritingAttempt> Writing => Set<WritingAttempt>();
    public DbSet<Group> Groups => Set<Group>();
    public DbSet<Word> Words => Set<Word>();
    public DbSet<Review> Reviews => Set<Review>();
    public DbSet<StudySession> Sessions => Set<StudySession>();
    public DbSet<ContextExercise> Exercises => Set<ContextExercise>();
    public DbSet<AiSettings> Preferences => Set<AiSettings>();
    public DbSet<AiCache> Cache => Set<AiCache>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        builder.Entity<Word>().Property(w => w.Notes).HasConversion(
            v => JsonSerializer.Serialize(v, JsonSerializerOptions.Web),
            v => JsonSerializer.Deserialize<LexicalNotes>(v, JsonSerializerOptions.Web));
        builder.Entity<ContextExercise>().Property(e => e.Assessment).HasConversion(
            v => JsonSerializer.Serialize(v, JsonSerializerOptions.Web),
            v => JsonSerializer.Deserialize<Assessment>(v, JsonSerializerOptions.Web));
        builder.Entity<ContextExercise>().HasOne<Word>().WithMany().HasForeignKey(e => e.WordId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.Entity<Group>().HasIndex(g => g.NameKey).IsUnique();
        builder.Entity<Word>().HasIndex(w => new { w.GroupId, w.TermKey }).IsUnique();
        builder.Entity<Word>().HasOne<Group>().WithMany().HasForeignKey(w => w.GroupId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.Entity<Review>().HasOne<Word>().WithMany().HasForeignKey(r => r.WordId)
            .OnDelete(DeleteBehavior.Cascade);

        // SQLite stores timestamps without DateTimeKind. All times in this app are UTC.
        foreach (var entity in builder.Model.GetEntityTypes())
            foreach (var property in entity.GetProperties().Where(p => p.ClrType == typeof(DateTime)))
                builder.Entity(entity.ClrType).Property<DateTime>(property.Name)
                    .HasConversion(v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));

        builder.Entity<Group>().HasData(
            new Group { Id = 1, Name = "Work", NameKey = "WORK" },
            new Group { Id = 2, Name = "Travel", NameKey = "TRAVEL" },
            new Group { Id = 3, Name = "Decisions", NameKey = "DECISIONS" });

        builder.Entity<Word>().HasData(
            Seed(1, 1, "take responsibility", "брати на себе відповідальність", "I take responsibility for the project."),
            Seed(2, 2, "run into trouble", "зіткнутися з труднощами", "Call me if you run into trouble."),
            Seed(3, 3, "come up with a solution", "знайти рішення", "We need to come up with a solution."),
            Seed(4, 1, "meet a deadline", "вкластися у строк", "We stayed late to meet a deadline."),
            Seed(5, 1, "make progress", "досягати успіхів", "You'll make progress with practice."),
            Seed(6, 2, "book a flight", "забронювати авіаквиток", "Let's book a flight to Rome."),
            Seed(7, 2, "get lost", "заблукати", "Take a map so you don't get lost."),
            Seed(8, 3, "weigh the options", "зважити варіанти", "Let's weigh the options before we decide."),
            Seed(9, 3, "make a choice", "зробити вибір", "It's time to make a choice."),
            Seed(10, 1, "work overtime", "працювати понаднормово", "I rarely work overtime."),
            Seed(11, 2, "check in", "зареєструватися", "We can check in online."),
            Seed(12, 3, "change your mind", "передумати", "Call me if you change your mind."));
    }

    private static Word Seed(int id, int groupId, string term, string translation, string example) =>
        new()
        {
            Id = id,
            GroupId = groupId,
            Term = term,
            TermKey = term.ToUpperInvariant(),
            Translation = translation,
            Example = example,
            DueAt = DateTime.UnixEpoch
        };
}
