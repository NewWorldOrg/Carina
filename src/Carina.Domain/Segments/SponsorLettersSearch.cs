namespace Carina.Domain.Segments;

public static class SponsorLettersSearch
{
    public const char First = '提';

    public const char Second = '供';

    public const float LeastLikeness = 0.5f;

    public const double NearestGap = 1.3;

    public const double FarthestGap = 2.15;

    public const int AtMostInAPicture = 8;

    public static readonly IReadOnlyList<int> Sizes = [19, 20, 21, 22, 23, 24, 25, 26, 28, 29, 31, 32, 34, 36];

    private static readonly Lazy<Pair[]> Pairs = new(() => [.. Sizes.Select(Pair.Of)]);

    public static IReadOnlyList<SponsorLettersPlace> In(GreyPicture picture, CancellationToken cancellationToken)
    {
        LetterEdges edges = LetterEdges.Of(picture);
        List<SponsorLettersPlace> found = [];

        foreach (Pair pair in Pairs.Value)
        {
            for (int y = 0; y <= LetterEdges.Height - pair.Side; y++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                found.AddRange(Along(edges, y, pair));
            }
        }

        return Apart(found);
    }

    private static IEnumerable<SponsorLettersPlace> Along(LetterEdges edges, int y, Pair pair)
    {
        float[] first = edges.LikenessAlong(y, pair.First, pair.Side);

        return Enumerable.Range(0, first.Length)
            .Where(x => first[x] >= LeastLikeness)
            .Select(x => WithTheSecond(edges, x, y, pair, first[x]))
            .Where(place => place.Likeness >= LeastLikeness);
    }

    private static SponsorLettersPlace WithTheSecond(LetterEdges edges, int x, int y, Pair pair, float first)
    {
        int nearest = (int)(pair.Size * NearestGap);
        int farthest = Math.Min((int)(pair.Size * FarthestGap), LetterEdges.Width - pair.Side - x);

        return Enumerable.Range(nearest, Math.Max(0, farthest - nearest))
            .Select(gap => new SponsorLettersPlace(x, y, pair.Size, gap, Math.Min(first, BestAround(edges, x + gap, y, pair))))
            .DefaultIfEmpty()
            .MaxBy(place => place.Likeness);
    }

    private static float BestAround(LetterEdges edges, int x, int y, Pair pair)
        => Enumerable.Range(y - 1, 3)
            .Where(row => row >= 0 && row <= LetterEdges.Height - pair.Side)
            .Max(row => edges.LikenessAt(x, row, pair.Second, pair.Side));

    private static List<SponsorLettersPlace> Apart(List<SponsorLettersPlace> found)
    {
        List<SponsorLettersPlace> apart = [];

        foreach (SponsorLettersPlace place in found.OrderByDescending(place => place.Likeness))
        {
            if (apart.Count < AtMostInAPicture && !apart.Exists(better => better.IsAt(place, better.Size / 2.0)))
            {
                apart.Add(place);
            }
        }

        return apart;
    }

    private sealed record Pair(int Size, int Side, float[] First, float[] Second)
    {
        public static Pair Of(int size)
            => new(
                size,
                LetterEdges.SideOf(size),
                LetterEdges.Template(LetterShapes.OfTheSponsors, SponsorLettersSearch.First, size),
                LetterEdges.Template(LetterShapes.OfTheSponsors, SponsorLettersSearch.Second, size));
    }
}
