namespace Carina.Domain.Segments;

public static class SponsorPictures
{
    public const byte HardChange = 20;

    public const byte Moving = 2;

    public const double MostMoving = 0.25;

    public const double MostMovingInAll = 0.1;

    public const int MostInARow = 4;

    public static readonly TimeSpan Each = TimeSpan.FromSeconds(5);

    public static readonly TimeSpan EachWithin = TimeSpan.FromSeconds(0.25);

    public static readonly TimeSpan EndsWithin = TimeSpan.FromSeconds(0.5);

    private static readonly TimeSpan ReachOfTwo = ((Each + EachWithin) * 2) + EndsWithin;

    private static readonly TimeSpan ReachOfARow = ((Each + EachWithin) * (MostInARow + 1)) + EndsWithin;

    public static TimeSpan? Before(SegmentEvidence evidence, TimeSpan ends)
    {
        ArgumentNullException.ThrowIfNull(evidence);

        PlacedFrame[] frames = Between(evidence.Frames, ends - ReachOfTwo, ends + EndsWithin);
        int[] changes = ChangesIn(frames);

        return changes
            .Zip(changes.Skip(1), changes.Skip(2))
            .Where(two => IsOne(frames, two.First, two.Second) && IsOne(frames, two.Second, two.Third) && frames[two.Third].At >= ends - EndsWithin)
            .Select(two => (TimeSpan?)frames[two.First].At)
            .FirstOrDefault();
    }

    public static ThemePlace TakenOff(SegmentEvidence evidence, ThemePlace film)
    {
        ArgumentNullException.ThrowIfNull(evidence);
        ArgumentNullException.ThrowIfNull(film);

        return film with
        {
            Starts = EndOfTheRowAt(evidence, film.Starts) ?? film.Starts,
            Ends = RowAt(evidence, film.Ends)?.First ?? film.Ends,
        };
    }

    public static TimeSpan? EndOfTheRowAt(SegmentEvidence evidence, TimeSpan at)
    {
        ArgumentNullException.ThrowIfNull(evidence);

        return RowAt(evidence, at)?.End;
    }

    public static bool Fill(SegmentEvidence evidence, TimeSpan from, TimeSpan to)
    {
        ArgumentNullException.ThrowIfNull(evidence);

        PlacedFrame[] frames = Between(evidence.Frames, from - EndsWithin, to - EndsWithin);
        PlacedFrame[] inside = [.. frames.Where(frame => frame.At >= from + EndsWithin)];
        TimeSpan[] changes = [.. frames.Where(frame => frame.Light.Change >= HardChange).Select(frame => frame.At)];
        TimeSpan[] later = [.. changes.Where(change => change >= from + EndsWithin)];
        TimeSpan[] starts = [from, .. changes.Except(later).TakeLast(1)];

        return starts.Any(start => later.Any(change => change - start >= Each - EachWithin) && later.All(change => IsAfterWholePictures(change - start))) && StandStill(inside);
    }

    public static bool StandStill(SegmentEvidence evidence, TimeSpan from, TimeSpan to)
    {
        ArgumentNullException.ThrowIfNull(evidence);

        return StandStill([.. Between(evidence.Frames, from + EndsWithin, to - EndsWithin).Where(frame => !IsLost(evidence, frame.At))]);
    }

    private static bool IsLost(SegmentEvidence evidence, TimeSpan at) => evidence.Gaps.Any(gap => gap.From <= at && gap.Until > at);

    private static bool StandStill(PlacedFrame[] frames)
        => frames.Length > 0 && frames.Count(frame => frame.Light.Change is >= Moving and < HardChange) <= frames.Length * MostMovingInAll;

    private static (TimeSpan First, TimeSpan End)? RowAt(SegmentEvidence evidence, TimeSpan edge)
    {
        PlacedFrame[] frames = Between(evidence.Frames, edge - ReachOfARow, edge + ReachOfARow);
        int[] changes = ChangesIn(frames);

        for (int first = 0, end = 0; first < changes.Length; first = end + 1, end = first)
        {
            while (end + 1 < changes.Length && IsOne(frames, changes[end], changes[end + 1]))
            {
                end++;
            }

            (TimeSpan First, TimeSpan End) row = (frames[changes[first]].At, frames[changes[end]].At);

            if (end - first is >= 2 and <= MostInARow && edge >= row.First - EndsWithin && edge <= row.End + EndsWithin)
            {
                return row;
            }
        }

        return null;
    }

    private static int[] ChangesIn(PlacedFrame[] frames) => [.. Enumerable.Range(0, frames.Length).Where(at => frames[at].Light.Change >= HardChange)];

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
