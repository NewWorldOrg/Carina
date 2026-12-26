namespace Carina.Domain.Segments;

public readonly record struct LogoSecond(bool Shown, double Drawn, double AroundOverUsual);

public sealed class LogoSeconds
{
    public const double GoneShare = 0.85;

    public const double DrawnAsUsual = 0.85;

    public const double MostAroundOverUsual = 0.2;

    public const int LongAsUsual = 10;

    public static readonly TimeSpan AwayFromTheCuts = TimeSpan.FromSeconds(0.6);

    private readonly LogoSecond[] seconds;

    public LogoSeconds(IEnumerable<LogoSecond> seconds)
    {
        ArgumentNullException.ThrowIfNull(seconds);

        this.seconds = [.. seconds];
        Shown = [.. this.seconds.Select(second => second.Shown)];
    }

    public bool[] Shown { get; }

    public bool IsGone(TimeSpan from, TimeSpan to, double share = GoneShare)
    {
        (LogoSecond[] read, int all) = Inside(from, to);

        return read.Length > 0 && read.Count(second => !second.Shown) / (double)all >= share;
    }

    public bool StaysAsUsual(TimeSpan from, TimeSpan to)
    {
        (LogoSecond[] read, int all) = Inside(from, to);

        return AreAsUsual(read, all);
    }

    public bool IsDrawnThrough(TimeSpan from, TimeSpan to)
    {
        (LogoSecond[] read, int all) = Inside(from, to);

        return IsDrawn(read, all);
    }

    public bool StaysAsUsualForLong(TimeSpan from, TimeSpan to)
    {
        (LogoSecond[] read, _) = Inside(from, to);

        return Enumerable.Range(0, Math.Max(0, read.Length - LongAsUsual + 1)).Any(first => AreAsUsual(read[first..(first + LongAsUsual)], LongAsUsual));
    }

    private static bool AreAsUsual(LogoSecond[] read, int all)
        => IsDrawn(read, all) && read.Average(second => second.AroundOverUsual) <= MostAroundOverUsual;

    private static bool IsDrawn(LogoSecond[] read, int all) => read.Length > 0 && read.Sum(second => second.Drawn) / all >= DrawnAsUsual;

    private (LogoSecond[] Read, int All) Inside(TimeSpan from, TimeSpan to)
    {
        int first = Math.Max(0, (int)Math.Ceiling((from + AwayFromTheCuts).TotalSeconds));
        int end = (int)Math.Floor((to - AwayFromTheCuts).TotalSeconds) + 1;

        return end > first ? (seconds[Math.Min(first, seconds.Length)..Math.Min(end, seconds.Length)], end - first) : ([], 0);
    }
}
