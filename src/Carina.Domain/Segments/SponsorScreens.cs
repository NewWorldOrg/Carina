namespace Carina.Domain.Segments;

public static class SponsorScreens
{
    public static readonly TimeSpan Shortest = TimeSpan.FromSeconds(3);

    public static readonly TimeSpan Longest = TimeSpan.FromSeconds(20.5);

    public static IReadOnlyList<PiecesToSee> Choose(IReadOnlyList<BoundaryCandidate> candidates, IReadOnlyList<AdvertRule> rules, int starts)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        ArgumentNullException.ThrowIfNull(rules);

        int[] cuts = [.. Enumerable.Range(starts, Math.Max(0, candidates.Count - starts)).Where(at => candidates[at].Cut is not null)];

        return
        [
            .. cuts.Zip(cuts.Skip(1))
                .Where(ends => AdvertsByLength.MayEndAnAdvert(candidates[ends.First]) && AdvertsByLength.MayEndAnAdvert(candidates[ends.Second]))
                .Where(ends => Enumerable.Range(ends.First, ends.Second - ends.First).All(piece => rules[piece] is not AdvertRule.None))
                .Select(ends => new PiecesToSee(ends.First, ends.Second, new PlaceToSee(candidates[ends.First].Cut!.At, candidates[ends.Second].Cut!.At)))
                .Where(pieces => IsAsLongAsAScreen(pieces.Place.Ends - pieces.Place.Starts)),
        ];
    }

    private static bool IsAsLongAsAScreen(TimeSpan length) => length >= Shortest && length <= Longest;
}

public sealed record PiecesToSee(int First, int End, PlaceToSee Place);
