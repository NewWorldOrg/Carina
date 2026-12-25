namespace Carina.Domain.Segments;

public readonly record struct BestStretch(int First, int End, int Worth)
{
    public static BestStretch Of(ReadOnlySpan<int> worths)
    {
        BestStretch best = default;
        int first = 0;
        int worth = 0;

        for (int at = 0; at < worths.Length; at++)
        {
            if (worth <= 0)
            {
                first = at;
                worth = 0;
            }

            worth += worths[at];

            if (worth > best.Worth)
            {
                best = new BestStretch(first, at + 1, worth);
            }
        }

        return best;
    }

    public static IReadOnlyList<BestStretch> Each(int[] worths, int mostLost)
    {
        ArgumentNullException.ThrowIfNull(worths);

        return [.. Told(worths, mostLost).Where(stretch => stretch.Worth > 0)];
    }

    private static IEnumerable<BestStretch> Told(int[] worths, int mostLost)
    {
        BestStretch best = default;
        int first = 0;
        int worth = 0;

        for (int at = 0; at < worths.Length; at++)
        {
            if (worth <= 0 || best.Worth - worth >= mostLost)
            {
                yield return best;
                (best, first, worth) = (default, at, 0);
            }

            worth += worths[at];
            best = worth > best.Worth ? new BestStretch(first, at + 1, worth) : best;
        }

        yield return best;
    }
}
