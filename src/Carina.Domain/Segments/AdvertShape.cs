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

    public const int LongestCutByTheEdgeSteps = 2;

    public const byte CutLoudness = SoundLoudness.Silent;

    public static readonly TimeSpan CutFor = TimeSpan.FromSeconds(0.4);

    public static readonly TimeSpan Tolerance = TimeSpan.FromSeconds(0.5);

    public static readonly TimeSpan AloneOffTheGrid = TimeSpan.FromSeconds(0.1);

    public static readonly TimeSpan AloneSilenceShortest = TimeSpan.FromSeconds(0.9);

    public static readonly TimeSpan AloneSilenceLongest = TimeSpan.FromSeconds(1.1);

    private readonly BoundaryCandidate[] cuts;

    private readonly bool[] adverts;

    private readonly AdvertShapeRule[] rules;

    private AdvertShape(IReadOnlyList<BoundaryCandidate> candidates)
    {
        int[] at = [.. Enumerable.Range(0, candidates.Count).Where(index => candidates[index].Cut is not null)];

        cuts = [.. at.Select(index => candidates[index])];
        adverts = [.. cuts.Zip(cuts.Skip(1)).Select(pair => IsAsLongAsAnAdvert(pair.First, pair.Second))];
        rules = new AdvertShapeRule[Math.Max(0, candidates.Count - 1)];

        for (int between = 0; between < adverts.Length; between++)
        {
            rules.AsSpan(at[between]..at[between + 1]).Fill(Between(between));
        }

        int first = Array.FindIndex(at, index => index > 0);
        int last = Array.FindLastIndex(at, index => index < candidates.Count - 1);

        if (first >= 0 && candidates[0].IsRecordingEdge && IsDecided(first) && cuts[first].Cut!.At - candidates[0].At <= LongestCutByTheEdge)
        {
            CutByTheEdge(rules.AsSpan(..at[first]));
        }

        if (last >= 0 && candidates[^1].IsRecordingEdge && IsDecided(last - 1) && candidates[^1].At - cuts[last].Cut!.At <= LongestCutByTheEdge)
        {
            CutByTheEdge(rules.AsSpan(at[last]..));
        }
    }

    public static TimeSpan SliverWithin => BoundaryCandidates.MergedWithin;

    public static TimeSpan LongestCutByTheEdge => (SegmentGrid.Step * LongestCutByTheEdgeSteps) + Tolerance;

    public static AdvertShape Of(IReadOnlyList<BoundaryCandidate> candidates)
    {
        ArgumentNullException.ThrowIfNull(candidates);

        return new AdvertShape(candidates);
    }

    public static bool IsAsLongAsAnAdvert(BoundaryCandidate head, BoundaryCandidate tail)
    {
        ArgumentNullException.ThrowIfNull(head);
        ArgumentNullException.ThrowIfNull(tail);

        if (head.Cut is null || tail.Cut is null || tail.Cut.At <= head.Cut.At)
        {
            return false;
        }

        return IsAsLongAsAnAdvert(tail.Cut.At - head.Cut.At) || IsAsLongAsAnAdvert(tail.Cut.Ends - head.Cut.Ends);
    }

    public AdvertShapeRule RuleOf(int piece) => rules[piece];

    public AdvertShapeRule RuleOver(int first, int last)
        => rules.AsSpan(first..(last + 1)).Contains(AdvertShapeRule.None) ? AdvertShapeRule.None : rules[first];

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
        if (InARun(between) || IsASliver(between))
        {
            return AdvertShapeRule.Run;
        }

        return IsAlone(between) ? AdvertShapeRule.Alone : AdvertShapeRule.None;
    }

    private bool IsDecided(int between) => IsAnAdvert(between) || IsASliver(between);

    private bool IsAnAdvert(int between) => InARun(between) || (Has(between) && IsAlone(between));

    private bool IsASliver(int between)
        => between > 0 && between < adverts.Length - 1 && !adverts[between] && IsAnAdvert(between - 1) && IsAnAdvert(between + 1)
            && cuts[between + 1].Cut!.At - cuts[between].Cut!.At <= SliverWithin;

    private bool Has(int between) => between >= 0 && between < adverts.Length && adverts[between];

    private bool InARun(int between) => Has(between) && (Has(between - 1) || Has(between + 1));

    private bool IsAlone(int between)
    {
        AdvertCut head = cuts[between].Cut!;
        AdvertCut tail = cuts[between + 1].Cut!;

        return Has(between) && (SegmentGrid.Off(tail.At - head.At) <= AloneOffTheGrid || (IsAsSilentAsAnAdvertsEdge(head) && IsAsSilentAsAnAdvertsEdge(tail)));
    }

    private static bool IsAsLongAsAnAdvert(TimeSpan length) => length > TimeSpan.Zero && SegmentGrid.IsAsLongAsAnAdvert(length, length, Tolerance);

    private static bool IsAsSilentAsAnAdvertsEdge(AdvertCut cut)
        => cut.Length >= AloneSilenceShortest && cut.Length <= AloneSilenceLongest;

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
