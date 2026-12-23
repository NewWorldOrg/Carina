namespace Carina.Domain.Segments;

public sealed class AdvertsByLength
{
    public const int LongestSteps = 4;

    public const byte CutLoudness = SoundLoudness.Silent;

    public static readonly TimeSpan CutFor = TimeSpan.FromSeconds(0.4);

    public static readonly TimeSpan LongestCut = TimeSpan.FromSeconds(5);

    public static readonly TimeSpan Tolerance = TimeSpan.FromSeconds(0.5);

    public static readonly TimeSpan AloneOffTheGrid = TimeSpan.FromSeconds(0.1);

    public static readonly TimeSpan AloneSilenceShortest = TimeSpan.FromSeconds(0.9);

    public static readonly TimeSpan AloneSilenceLongest = TimeSpan.FromSeconds(1.1);

    public static readonly TimeSpan SilenceBeforeAPreview = TimeSpan.FromSeconds(2.5);

    public static readonly TimeSpan SilenceAfterAPreview = TimeSpan.FromSeconds(1.3);

    private readonly BoundaryCandidate[] cuts;

    private readonly bool[] bySound;

    private readonly bool[] adverts;

    private readonly AdvertRule[] rules;

    private readonly bool[] previews;

    private AdvertsByLength(IReadOnlyList<BoundaryCandidate> candidates, IReadOnlyList<PlacedFrame> pictureChanges, Func<TimeSpan, TimeSpan, bool> isTheProgramme)
    {
        int[] at = [.. Enumerable.Range(0, candidates.Count).Where(index => candidates[index].Cut is not null)];

        cuts = [.. at.Select(index => candidates[index])];
        bySound = [.. cuts.Zip(cuts.Skip(1), IsAsLongAsAnAdvert)];

        TimeSpan?[] changes = [.. cuts.Select(cut => StrongestIn(cut, pictureChanges))];

        adverts = [.. Enumerable.Range(0, bySound.Length).Select(between => Measured(between, changes) is { } advert && !isTheProgramme(advert.Starts, advert.Ends))];
        rules = new AdvertRule[Math.Max(0, candidates.Count - 1)];
        previews = new bool[rules.Length];

        for (int between = 0; between < adverts.Length; between++)
        {
            bool preview = IsAPreviewBetween(between);

            previews.AsSpan(at[between]..at[between + 1]).Fill(preview);
            rules.AsSpan(at[between]..at[between + 1]).Fill(preview ? AdvertRule.None : Between(between));
        }
    }

    public static TimeSpan SliverWithin => BoundaryCandidates.MergedWithin;

    public static AdvertsByLength Of(IReadOnlyList<BoundaryCandidate> candidates, IReadOnlyList<PlacedFrame> pictureChanges, Func<TimeSpan, TimeSpan, bool> isTheProgramme)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        ArgumentNullException.ThrowIfNull(pictureChanges);
        ArgumentNullException.ThrowIfNull(isTheProgramme);

        return new AdvertsByLength(candidates, pictureChanges, isTheProgramme);
    }

    public static bool MayEndAnAdvert(BoundaryCandidate candidate)
    {
        ArgumentNullException.ThrowIfNull(candidate);

        return candidate.Cut is { StandsForLostSound: false } cut && cut.Length <= LongestCut;
    }

    public static bool IsAsLongAsAnAdvert(BoundaryCandidate head, BoundaryCandidate tail)
    {
        ArgumentNullException.ThrowIfNull(head);
        ArgumentNullException.ThrowIfNull(tail);

        if (!MayEndAnAdvert(head) || !MayEndAnAdvert(tail) || tail.Cut!.At <= head.Cut!.At)
        {
            return false;
        }

        return IsAsLongAsAnAdvert(tail.Cut.At - head.Cut.At) || IsAsLongAsAnAdvert(tail.Cut.Ends - head.Cut.Ends);
    }

    public static bool IsAsLongAsAnAdvert(TimeSpan length) => length > TimeSpan.Zero && SegmentGrid.IsAsLongAsAnAdvert(length, length, Tolerance);

    public static bool IsBetweenAPreviewsSilences(BoundaryCandidate head, BoundaryCandidate tail)
    {
        ArgumentNullException.ThrowIfNull(head);
        ArgumentNullException.ThrowIfNull(tail);

        return head.Cut?.Length >= SilenceBeforeAPreview && tail.Cut?.Length >= SilenceAfterAPreview;
    }

    public AdvertRule RuleOf(int piece) => rules[piece];

    public bool IsAPreview(int piece) => previews[piece];

    public bool EdgesAnAdvert(BoundaryCandidate candidate)
    {
        int at = Array.IndexOf(cuts, candidate);

        return at >= 0 && (Has(at - 1) || Has(at));
    }

    public double Beside(BoundaryCandidate head, BoundaryCandidate tail)
    {
        int from = Array.IndexOf(cuts, head);

        return from >= 0 && Array.IndexOf(cuts, tail) == from + 1 && InARun(from) && !IsAPreviewBetween(from) ? 1 : 0;
    }

    private AdvertRule Between(int between)
    {
        if (InARun(between) || IsASliver(between))
        {
            return AdvertRule.Run;
        }

        return IsAlone(between) ? AdvertRule.Alone : AdvertRule.None;
    }

    private bool IsAPreviewBetween(int between) => IsAnAdvert(between) && IsBetweenAPreviewsSilences(cuts[between], cuts[between + 1]);

    private bool IsAnAdvert(int between) => InARun(between) || (Has(between) && IsAlone(between));

    private bool IsASliver(int between)
        => between > 0 && between < adverts.Length - 1 && !adverts[between] && IsAnAdvert(between - 1) && IsAnAdvert(between + 1)
            && cuts[between + 1].Cut!.At - cuts[between].Cut!.At <= SliverWithin;

    private bool Has(int between) => between >= 0 && between < adverts.Length && adverts[between];

    private bool InARun(int between) => Has(between) && (Has(between - 1) || Has(between + 1));

    private AdvertStretch? Measured(int between, TimeSpan?[] changes)
    {
        if (bySound[between])
        {
            return new AdvertStretch(cuts[between].Cut!.At, cuts[between + 1].Cut!.At);
        }

        return changes[between] is { } starts && changes[between + 1] is { } ends && SegmentGrid.IsAsLongAsAnAdvert(ends - starts, ends - starts, ThemesByLength.ByPictureWithin)
            ? new AdvertStretch(starts, ends)
            : null;
    }

    private bool IsAlone(int between)
    {
        AdvertCut head = cuts[between].Cut!;
        AdvertCut tail = cuts[between + 1].Cut!;

        return Has(between)
            && bySound[between]
            && (SegmentGrid.Off(tail.At - head.At) <= AloneOffTheGrid
                || SegmentGrid.Off(tail.Ends - head.Ends) <= AloneOffTheGrid
                || (IsAsSilentAsAnAdvertsEdge(head) && IsAsSilentAsAnAdvertsEdge(tail)));
    }

    private static TimeSpan? StrongestIn(BoundaryCandidate cut, IReadOnlyList<PlacedFrame> pictureChanges)
        => MayEndAnAdvert(cut)
            ? pictureChanges.Where(change => ThemesByLength.IsIn(change.At, cut.Cut!)).OrderByDescending(change => change.Light.Change).Select(change => (TimeSpan?)change.At).FirstOrDefault()
            : null;

    private static bool IsAsSilentAsAnAdvertsEdge(AdvertCut cut)
        => cut.Length >= AloneSilenceShortest && cut.Length <= AloneSilenceLongest;
}
