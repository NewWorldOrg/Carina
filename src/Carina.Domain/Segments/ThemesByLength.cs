namespace Carina.Domain.Segments;

public static class ThemesByLength
{
    public const double QuietDbfs = -70;

    public const byte LeastChange = 8;

    public static readonly TimeSpan Length = TimeSpan.FromSeconds(90);

    public static readonly TimeSpan SilentHead = TimeSpan.FromSeconds(0.5);

    public static readonly TimeSpan ByPictureWithin = TimeSpan.FromSeconds(0.15);

    public static readonly TimeSpan BySoundWithin = TimeSpan.FromSeconds(0.25);

    public static readonly TimeSpan ShortestQuiet = TimeSpan.FromSeconds(0.3);

    public static readonly TimeSpan BesideTheQuiet = TimeSpan.FromSeconds(0.05);

    public static readonly TimeSpan SponsorWithin = TimeSpan.FromSeconds(0.5);

    public static readonly IReadOnlyList<TimeSpan> Sponsors = [TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10)];

    public static TimeSpan LongestQuiet => AdvertsByLength.LongestCut;

    public static IReadOnlyList<ThemePlace> Find(SegmentEvidence evidence, ThemeSurroundings around)
    {
        ArgumentNullException.ThrowIfNull(evidence);
        ArgumentNullException.ThrowIfNull(around);

        Slot[] seen = [.. ByPicture(evidence).OrderBy(slot => slot.Off)];
        IEnumerable<Slot> heard = BySound(around.Cuts)
            .Where(silences => !seen.Any(slot => IsIn(slot.Starts, silences.Head) && IsIn(slot.Ends, silences.Tail)))
            .Select(silences => new Slot(silences.Head.At, silences.Tail.At, Missed(silences.Head, silences.Tail)))
            .OrderBy(slot => slot.Off);

        return [.. seen.Concat(heard).Select(slot => Placed(slot, around)).OfType<ThemePlace>()];
    }

    public static bool IsIn(TimeSpan edge, AdvertCut silence)
    {
        ArgumentNullException.ThrowIfNull(silence);

        return IsIn(edge, silence.Starts, silence.Ends);
    }

    private static IEnumerable<Slot> ByPicture(SegmentEvidence evidence)
    {
        PlacedFrame[] changes = [.. evidence.Frames.ToArray().Where(frame => frame.Light.Change >= LeastChange)];
        PlacedFrame[][] quiets = [.. evidence.Quiets(QuietDbfs, ShortestQuiet, LongestQuiet).Select(quiet => In(quiet, changes)).Where(inside => inside.Length > 0)];

        return quiets.SelectMany((head, at) => quiets
            .Skip(at + 1)
            .TakeWhile(tail => tail[0].At - head[^1].At <= Length + ByPictureWithin)
            .Select(tail => Clearest(head, tail))
            .OfType<Slot>());
    }

    private static PlacedFrame[] In(QuietStretch quiet, PlacedFrame[] changes) => [.. changes.Where(change => IsIn(change.At, quiet.From, quiet.To))];

    private static bool IsIn(TimeSpan change, TimeSpan from, TimeSpan to) => change >= from - BesideTheQuiet && change <= to + BesideTheQuiet;

    private static Slot? Clearest(PlacedFrame[] head, PlacedFrame[] tail)
        => head
            .SelectMany(_ => tail, (first, last) => (First: first, Last: last, Off: (last.At - first.At - Length).Duration()))
            .Where(pair => pair.Off <= ByPictureWithin)
            .OrderByDescending(pair => Math.Min(pair.First.Light.Change, pair.Last.Light.Change))
            .ThenBy(pair => pair.Off)
            .Select(pair => (Slot?)new Slot(pair.First.At, pair.Last.At, pair.Off))
            .FirstOrDefault();

    private static IEnumerable<(AdvertCut Head, AdvertCut Tail)> BySound(IReadOnlyList<AdvertCut> cuts)
        => cuts.SelectMany((head, at) => cuts
            .Skip(at + 1)
            .TakeWhile(tail => tail.Starts <= Due(head) + BySoundWithin)
            .Where(tail => Missed(head, tail) <= BySoundWithin)
            .Select(tail => (head, tail)));

    private static TimeSpan Due(AdvertCut head) => head.Ends + Length - SilentHead;

    private static TimeSpan Missed(AdvertCut head, AdvertCut tail) => new[] { tail.Starts - Due(head), Due(head) - tail.Ends, TimeSpan.Zero }.Max();

    private static ThemePlace? Placed(Slot slot, ThemeSurroundings around)
    {
        TimeSpan[] inside = [.. around.Cuts.Select(cut => cut.At).Where(at => at > slot.Starts && at < slot.Ends)];

        if (around.ThemeAt(slot.Starts, slot.Ends) is not { } kind || inside.Any(at => IsAnAdvertAway(at, slot)))
        {
            return null;
        }

        ThemePlace place = new(kind, slot.Starts, inside.FirstOrDefault(at => IsBeforeTheSponsor(at, slot), slot.Ends)) { SlotEnds = slot.Ends };

        return around.ReachesIntoAdverts(place) || around.MayBeAPartBetweenAdverts(place) ? null : place;
    }

    private static bool IsAnAdvertAway(TimeSpan at, Slot slot)
        => AdvertsByLength.IsAsLongAsAnAdvert(at - slot.Starts) || AdvertsByLength.IsAsLongAsAnAdvert(slot.Ends - at);

    private static bool IsBeforeTheSponsor(TimeSpan at, Slot slot) => Sponsors.Any(sponsor => (slot.Ends - at - sponsor).Duration() <= SponsorWithin);

    private readonly record struct Slot(TimeSpan Starts, TimeSpan Ends, TimeSpan Off);
}
