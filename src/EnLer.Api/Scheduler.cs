public interface ISrsScheduler
{
    (int Days, DateTime DueAt) Schedule(int previousDays, int rating, DateTime now);
}

public sealed class BasicScheduler : ISrsScheduler
{
    public (int Days, DateTime DueAt) Schedule(int previousDays, int rating, DateTime now)
    {
        int days = rating switch
        {
            1 => 0,
            2 => Math.Max(1, (int)Math.Ceiling(previousDays * 1.25)),
            3 => Math.Max(3, previousDays * 2),
            4 => Math.Max(7, previousDays * 3),
            _ => throw new ArgumentOutOfRangeException(nameof(rating))
        };
        days = Math.Min(days, 3650);
        return (days, days == 0 ? now.AddMinutes(10) : now.AddDays(days));
    }
}
