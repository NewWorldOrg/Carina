namespace Carina.Domain.Segments;

public static class SegmentRules
{
    public const int Version = 3;

    public static SegmentThresholds Thresholds { get; } = new(-55, 0.10, 0.30, 1.0, -3.0, 1, 10, 10);

    public static IReadOnlyList<SegmentSpan> Spans(IReadOnlyList<AdvertStretch> adverts, IReadOnlyList<ThemePlace> themes, TimeSpan length)
    {
        ArgumentNullException.ThrowIfNull(adverts);
        ArgumentNullException.ThrowIfNull(themes);

        Decided[] decided =
        [
            .. adverts.Select(advert => new Decided(Told(advert.Starts, length), Told(advert.Ends, length), SegmentKind.Break)),
            .. themes.Select(theme => new Decided(Told(theme.Starts, length), Told(theme.Ends, length), theme.Kind)),
        ];
        TimeSpan[] edges = [.. decided.SelectMany(part => new[] { part.Starts, part.Ends }).Append(TimeSpan.Zero).Append(length).Distinct().Order()];
        List<Decided> laid = [];

        foreach ((TimeSpan from, TimeSpan to) in edges.Zip(edges.Skip(1)))
        {
            SegmentKind kind = decided.Where(part => part.Starts <= from && part.Ends >= to).Select(part => part.Kind).FirstOrDefault(SegmentKind.Programme);

            if (laid.Count > 0 && laid[^1].Kind == kind)
            {
                laid[^1] = laid[^1] with { Ends = to };
                continue;
            }

            laid.Add(new Decided(from, to, kind));
        }

        return [.. laid.Select(part => new SegmentSpan(part.Starts, part.Ends, part.Kind, part.Kind is SegmentKind.Programme ? null : 1))];
    }

    private static TimeSpan Told(TimeSpan at, TimeSpan length)
    {
        TimeSpan rounded = SegmentSequence.Rounded(at, length);

        return rounded + SegmentSequence.Resolution > length ? length : rounded;
    }

    private readonly record struct Decided(TimeSpan Starts, TimeSpan Ends, SegmentKind Kind);
}
