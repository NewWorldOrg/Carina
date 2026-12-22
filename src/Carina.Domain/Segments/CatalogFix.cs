namespace Carina.Domain.Segments;

public sealed record CatalogFix
{
    public CatalogFix(SegmentKind kind, double chance)
    {
        if (!Enum.IsDefined(kind))
        {
            throw new ArgumentOutOfRangeException(nameof(kind), kind, "A segment is fixed to one of the kinds of segment.");
        }

        if (!(chance is > 0 and <= 1))
        {
            throw new ArgumentOutOfRangeException(nameof(chance), chance, "A segment is fixed at a chance above 0, up to 1.");
        }

        Kind = kind;
        Chance = chance;
    }

    public SegmentKind Kind { get; }

    public double Chance { get; }

    public static CatalogFix? Over(IReadOnlyList<CatalogHeard> catalog, TimeSpan from, TimeSpan to)
    {
        ArgumentNullException.ThrowIfNull(catalog);

        return catalog
            .Where(heard => heard is { Kind: SegmentKind, Confidence: > 0 } && heard.Starts < to && heard.Ends > from)
            .GroupBy(heard => heard.Kind!.Value)
            .Where(kind => Union(kind, from, to) * 2 > to - from)
            .Select(kind => new CatalogFix(kind.Key, kind.Max(heard => heard.Confidence!.Value)))
            .OrderByDescending(fix => fix.Chance)
            .ThenBy(fix => fix.Kind)
            .FirstOrDefault();
    }

    private static TimeSpan Union(IEnumerable<CatalogHeard> heard, TimeSpan starts, TimeSpan ends)
    {
        TimeSpan total = TimeSpan.Zero;
        TimeSpan reached = starts;

        foreach (CatalogHeard stretch in heard.OrderBy(stretch => stretch.Starts))
        {
            TimeSpan from = stretch.Starts > reached ? stretch.Starts : reached;
            TimeSpan to = stretch.Ends < ends ? stretch.Ends : ends;

            if (to > from)
            {
                total += to - from;
                reached = to;
            }
        }

        return total;
    }
}
