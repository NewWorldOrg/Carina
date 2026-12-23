namespace Carina.Domain.Segments;

public static class SponsorPictures
{
    public const byte HardChange = 20;

    public const byte Moving = 2;

    public const double MostMoving = 0.25;

    public const double MostMovingInAll = 0.1;

    public static readonly TimeSpan Each = TimeSpan.FromSeconds(5);

    public static readonly TimeSpan EachWithin = TimeSpan.FromSeconds(0.25);

    public static readonly TimeSpan EndsWithin = TimeSpan.FromSeconds(0.5);

    public static TimeSpan? Before(SegmentEvidence evidence, TimeSpan ends)
    {
        ArgumentNullException.ThrowIfNull(evidence);

        TimeSpan earliest = ends - EndsWithin - ((Each + EachWithin) * 2);
        PlacedFrame[] frames = [.. evidence.Frames.ToArray().Where(frame => frame.At >= earliest && frame.At <= ends + EndsWithin)];
        int[] changes = [.. Enumerable.Range(0, frames.Length).Where(at => frames[at].Light.Change >= HardChange)];

        return changes
            .Zip(changes.Skip(1), changes.Skip(2))
            .Where(change => frames[change.Third].At >= ends - EndsWithin && IsOne(frames, change.First, change.Second) && IsOne(frames, change.Second, change.Third))
            .Select(change => (TimeSpan?)frames[change.First].At)
            .FirstOrDefault();
    }

    public static bool Fill(SegmentEvidence evidence, TimeSpan from, TimeSpan to)
    {
        ArgumentNullException.ThrowIfNull(evidence);

        PlacedFrame[] frames = Between(evidence.Frames, from - EndsWithin, to - EndsWithin);
        PlacedFrame[] inside = [.. frames.Where(frame => frame.At >= from + EndsWithin)];
        TimeSpan[] changes = [.. frames.Where(frame => frame.Light.Change >= HardChange).Select(frame => frame.At)];
        TimeSpan[] later = [.. changes.Where(change => change >= from + EndsWithin)];
        TimeSpan[] starts = [from, .. changes.Except(later).TakeLast(1)];

        return starts.Any(start => later.Any(change => change - start >= Each - EachWithin) && later.All(change => IsAfterWholePictures(change - start)))
            && inside.Count(frame => frame.Light.Change is >= Moving and < HardChange) <= inside.Length * MostMovingInAll;
    }

    private static bool IsAfterWholePictures(TimeSpan change)
    {
        TimeSpan over = TimeSpan.FromTicks(change.Ticks % Each.Ticks);

        return over <= EachWithin || Each - over <= EachWithin;
    }

    private static PlacedFrame[] Between(ReadOnlySpan<PlacedFrame> frames, TimeSpan from, TimeSpan to)
    {
        int first = 0;

        while (first < frames.Length && frames[first].At < from)
        {
            first++;
        }

        int end = first;

        while (end < frames.Length && frames[end].At <= to)
        {
            end++;
        }

        return frames[first..end].ToArray();
    }

    private static bool IsOne(PlacedFrame[] frames, int from, int to)
        => (frames[to].At - frames[from].At - Each).Duration() <= EachWithin
            && frames[(from + 1)..to].Count(frame => frame.Light.Change >= Moving) <= (to - from - 1) * MostMoving;
}
