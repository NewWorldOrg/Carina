namespace Carina.Domain.Segments;

public sealed class WordsAroundAdverts
{
    public static readonly TimeSpan Shortest = TimeSpan.FromSeconds(3);

    public static readonly TimeSpan Longest = TimeSpan.FromSeconds(65);

    public static readonly TimeSpan AfterTheStart = TimeSpan.FromSeconds(300);

    public static readonly TimeSpan BeforeTheEnd = TimeSpan.FromSeconds(300);

    private readonly IReadOnlyList<BoundaryCandidate> candidates;

    private readonly IReadOnlyList<AdvertRule> rules;

    private readonly Func<int, bool> isAPreview;

    private readonly int starts;

    private readonly TimeSpan firstUntil;

    private readonly TimeSpan lastFrom;

    private readonly bool isTheNextKnown;

    private WordsAroundAdverts(IReadOnlyList<BoundaryCandidate> candidates, IReadOnlyList<AdvertRule> rules, Func<int, bool> isAPreview, int starts, TimeSpan ends, bool isTheNextKnown)
    {
        this.candidates = candidates;
        this.rules = rules;
        this.isAPreview = isAPreview;
        this.starts = starts;
        this.isTheNextKnown = isTheNextKnown;
        firstUntil = candidates.Skip(starts).Select(start => start.Cut?.At ?? start.At).FirstOrDefault() + AfterTheStart;
        lastFrom = ends - BeforeTheEnd;
    }

    public static IReadOnlyList<PiecesToHear> Choose(IReadOnlyList<BoundaryCandidate> candidates, IReadOnlyList<AdvertRule> rules, Func<int, bool> isAPreview, int starts, TimeSpan ends, bool isTheNextKnown)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(isAPreview);

        return new WordsAroundAdverts(candidates, [.. rules], isAPreview, starts, ends, isTheNextKnown).Chosen();
    }

    private PiecesToHear[] Chosen()
    {
        int[] cuts = [.. Enumerable.Range(starts, Math.Max(0, candidates.Count - starts)).Where(at => candidates[at].Cut is not null)];

        return [.. cuts.Zip(cuts.Skip(1), Between).OfType<PiecesToHear>()];
    }

    private PiecesToHear? Between(int first, int end)
    {
        if (!AdvertsByLength.MayEndAnAdvert(candidates[first]) || !AdvertsByLength.MayEndAnAdvert(candidates[end]))
        {
            return null;
        }

        TimeSpan from = candidates[first].Cut!.At;
        TimeSpan to = candidates[end].Cut!.At;

        return to - from >= Shortest && to - from <= Longest && ReasonFor(first, end, from) is { } reason
            ? new PiecesToHear(first, end, new PlaceToHear(from, to, reason))
            : null;
    }

    private PlaceToHearReason? ReasonFor(int first, int end, TimeSpan from)
    {
        int[] pieces = [.. Enumerable.Range(first, end - first)];

        if (pieces.All(IsAnAdvert))
        {
            return ReasonInAdverts(from);
        }

        return isTheNextKnown && !pieces.Any(piece => IsAnAdvert(piece) || isAPreview(piece)) && (IsAnAdvert(first - 1) || IsAnAdvert(end))
            ? PlaceToHearReason.BesideAdverts
            : null;
    }

    private PlaceToHearReason? ReasonInAdverts(TimeSpan from)
    {
        if (from > lastFrom)
        {
            return PlaceToHearReason.InAdverts;
        }

        return from < firstUntil ? PlaceToHearReason.InAdvertsAtTheStart : null;
    }

    private bool IsAnAdvert(int piece) => piece >= starts && piece < rules.Count && rules[piece] is not AdvertRule.None;
}

public sealed record PiecesToHear(int First, int End, PlaceToHear Place);
