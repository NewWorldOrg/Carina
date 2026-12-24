namespace Carina.Domain.Segments;

public static class SponsorPictures
{
    public const byte HardChange = 20;

    public const byte Moving = 2;

    public const double MostMoving = 0.25;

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

    private static bool IsOne(PlacedFrame[] frames, int from, int to)
        => (frames[to].At - frames[from].At - Each).Duration() <= EachWithin
            && frames[(from + 1)..to].Count(frame => frame.Light.Change >= Moving) <= (to - from - 1) * MostMoving;
}
