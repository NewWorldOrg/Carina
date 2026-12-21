namespace Carina.Domain.Segments;

public enum AdvertShapeRule
{
    None = 0,

    Run = 1,

    Alone = 2,

    CutByTheEdge = 3,
}

public sealed class AdvertShape
{
    public const int LongestSteps = 4;

    public const double CutDbfs = BoundaryCandidates.EditedDbfs;

    public static readonly TimeSpan CutFor = TimeSpan.FromSeconds(0.5);

    public static readonly TimeSpan AloneOffTheGrid = TimeSpan.FromSeconds(0.1);

    public static readonly TimeSpan AloneSilenceShortest = TimeSpan.FromSeconds(0.9);

    public static readonly TimeSpan AloneSilenceLongest = TimeSpan.FromSeconds(1.1);

    private readonly BoundaryCandidate[] cuts;

    private readonly bool[] adverts;

    private readonly AdvertShapeRule[] rules;

    private readonly SegmentThresholds thresholds;

    private AdvertShape(IReadOnlyList<BoundaryCandidate> candidates, SegmentThresholds thresholds)
    {
        this.thresholds = thresholds;

        TimeSpan tolerance = TimeSpan.FromSeconds(thresholds.GridToleranceSec);
        int[] at = [.. Enumerable.Range(0, candidates.Count).Where(index => IsACut(candidates[index], thresholds))];

        cuts = [.. at.Select(index => candidates[index])];
        adverts = [.. cuts.Zip(cuts.Skip(1)).Select(pair => IsAsLongAsAnAdvert(pair.First, pair.Second, tolerance))];
        rules = new AdvertShapeRule[Math.Max(0, candidates.Count - 1)];

        for (int between = 0; between < adverts.Length; between++)
        {
            rules.AsSpan(at[between]..at[between + 1]).Fill(Between(between));
        }

        int first = Array.FindIndex(at, index => index > 0);
        int last = Array.FindLastIndex(at, index => index < candidates.Count - 1);

        if (first >= 0 && candidates[0].IsRecordingEdge && InARun(first) && cuts[first].At - candidates[0].At <= LongestCutByTheEdge(tolerance))
        {
            CutByTheEdge(rules.AsSpan(..at[first]));
        }

        if (last >= 0 && candidates[^1].IsRecordingEdge && InARun(last - 1) && candidates[^1].At - cuts[last].At <= LongestCutByTheEdge(tolerance))
        {
            CutByTheEdge(rules.AsSpan(at[last]..));
        }
    }

    public static AdvertShape Of(IReadOnlyList<BoundaryCandidate> candidates, SegmentThresholds thresholds)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        ArgumentNullException.ThrowIfNull(thresholds);

        return new AdvertShape(candidates, thresholds);
    }

    public static bool IsACut(BoundaryCandidate candidate, SegmentThresholds thresholds)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        ArgumentNullException.ThrowIfNull(thresholds);

        return candidate.IsSilentCut && candidate.SilenceLength >= CutFor && candidate.SilenceDepth >= thresholds.SilenceDbfs - CutDbfs;
    }

    public static bool IsAsLongAsAnAdvert(BoundaryCandidate head, BoundaryCandidate tail, TimeSpan tolerance)
    {
        ArgumentNullException.ThrowIfNull(head);
        ArgumentNullException.ThrowIfNull(tail);

        if (tail.At <= head.At)
        {
            return false;
        }

        TimeSpan shortest = tail.Earliest - head.Latest > TimeSpan.Zero ? tail.Earliest - head.Latest : TimeSpan.Zero;

        return SegmentGrid.IsAsLongAsAnAdvert(shortest, tail.Latest - head.Earliest, tolerance);
    }

    public static TimeSpan LongestCutByTheEdge(TimeSpan tolerance) => (SegmentGrid.Step * LongestSteps) + tolerance;

    public AdvertShapeRule RuleOf(int piece) => rules[piece];

    public AdvertShapeRule RuleOver(int first, int last)
        => rules.AsSpan(first..(last + 1)).Contains(AdvertShapeRule.None) ? AdvertShapeRule.None : rules[first];

    public bool IsACut(BoundaryCandidate candidate) => IsACut(candidate, thresholds);

    public bool EdgesAnAdvert(BoundaryCandidate candidate)
    {
        int at = Array.IndexOf(cuts, candidate);

        return at >= 0 && (Has(at - 1) || Has(at));
    }

    public double Beside(BoundaryCandidate head, BoundaryCandidate tail)
    {
        int from = Array.IndexOf(cuts, head);

        return from >= 0 && Array.IndexOf(cuts, tail) == from + 1 && InARun(from) ? 1 : 0;
    }

    private AdvertShapeRule Between(int between)
    {
        if (InARun(between))
        {
            return AdvertShapeRule.Run;
        }

        return IsAlone(between) ? AdvertShapeRule.Alone : AdvertShapeRule.None;
    }

    private bool Has(int between) => between >= 0 && between < adverts.Length && adverts[between];

    private bool InARun(int between) => Has(between) && (Has(between - 1) || Has(between + 1));

    private bool IsAlone(int between)
    {
        BoundaryCandidate head = cuts[between];
        BoundaryCandidate tail = cuts[between + 1];

        return Has(between) && (SegmentGrid.Off(tail.At - head.At) <= AloneOffTheGrid || (IsAsSilentAsAnAdvertsEdge(head) && IsAsSilentAsAnAdvertsEdge(tail)));
    }

    private static bool IsAsSilentAsAnAdvertsEdge(BoundaryCandidate cut)
        => cut.SilenceLength >= AloneSilenceShortest && cut.SilenceLength <= AloneSilenceLongest;

    private static void CutByTheEdge(Span<AdvertShapeRule> pieces)
    {
        for (int at = 0; at < pieces.Length; at++)
        {
            if (pieces[at] is AdvertShapeRule.None)
            {
                pieces[at] = AdvertShapeRule.CutByTheEdge;
            }
        }
    }
}
