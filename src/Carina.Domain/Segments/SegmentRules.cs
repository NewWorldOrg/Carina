namespace Carina.Domain.Segments;

public static class SegmentRules
{
    public const int Version = 4;

    public static IReadOnlyList<SegmentSpan> Spans(IReadOnlyList<AdvertStretch> adverts, IReadOnlyList<ThemePlace> themes, TimeSpan length)
    {
        ArgumentNullException.ThrowIfNull(adverts);
        ArgumentNullException.ThrowIfNull(themes);

        Decided[] decided =
        [
            .. adverts.Select(advert => new Decided(Told(advert.Starts, length), Told(advert.Ends, length), SegmentKind.Break, 1)),
            .. themes.Select(theme => new Decided(Told(theme.Starts, length), Told(theme.Ends, length), theme.Kind, theme.Chance)),
        ];
        TimeSpan[] edges = [.. decided.SelectMany(part => new[] { part.Starts, part.Ends }).Append(TimeSpan.Zero).Append(length).Distinct().Order()];
        List<Decided> laid = [];

        foreach ((TimeSpan from, TimeSpan to) in edges.Zip(edges.Skip(1)))
        {
            Decided part = decided.FirstOrDefault(part => part.Starts <= from && part.Ends >= to, new Decided(from, to, SegmentKind.Programme, null));

            if (laid.Count > 0 && laid[^1].Kind == part.Kind)
            {
                laid[^1] = laid[^1] with { Ends = to };
                continue;
            }

            laid.Add(part with { Starts = from, Ends = to });
        }

        return [.. laid.Select(part => new SegmentSpan(part.Starts, part.Ends, part.Kind, part.Probability))];
    }

    private static TimeSpan Told(TimeSpan at, TimeSpan length)
    {
        TimeSpan rounded = SegmentDetection.Rounded(at);

        return rounded + SegmentDetection.Resolution > length ? length : rounded;
    }

    private readonly record struct Decided(TimeSpan Starts, TimeSpan Ends, SegmentKind Kind, double? Probability);
}
