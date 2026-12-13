public sealed class WritingAttempt
{
    public int Id { get; set; }
    public string? Situation { get; set; }
    public bool Planned { get; set; }
    public List<WritingTarget> Targets { get; set; } = [];
    public string? Answer { get; set; }
    public DateTime? Submitted { get; set; }
    public bool? Grammar { get; set; }
    public bool? Natural { get; set; }
    public bool? Context { get; set; }
    public string? Feedback { get; set; }
    public string? Correction { get; set; }
    public bool Disputed { get; set; }
}

// Snapshot the exact prompt so later dictionary edits do not change completed work.
public sealed class WritingTarget
{
    public int Id { get; set; }
    public int WordId { get; set; }
    public required string Term { get; set; }
    public required string Translation { get; set; }
    public required string Group { get; set; }
    public required string Example { get; set; }
    public bool Hint { get; set; }
    public string? Verdict { get; set; }
    public string? Note { get; set; }
    public bool? SelfCheck { get; set; }
}
