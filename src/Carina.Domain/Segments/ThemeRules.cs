namespace Carina.Domain.Segments;

public static class ThemeRules
{
    public static IReadOnlyList<ThemePlace> Of(SegmentEvidence evidence, SegmentContext context, IReadOnlyList<BoundaryCandidate> candidates, AdvertRules adverts)
    {
        ArgumentNullException.ThrowIfNull(evidence);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(candidates);
        ArgumentNullException.ThrowIfNull(adverts);

        if (!context.MayBeAnime)
        {
            return [];
        }

        ThemeSurroundings around = ThemeSurroundings.Of(evidence, context, candidates, adverts);
        IReadOnlyList<ThemePlace> slots = ThemesByLength.Find(evidence, around);
        IReadOnlyList<ThemePlace> songs = ThemesBySong.Find(evidence, context.Catalog, around);
        IReadOnlyList<ThemePlace> between = BetweenDigitalSilences(slots, context.Catalog, around);
        ThemePlace? opening = Decided(SegmentKind.Opening, slots, songs, between);
        ThemePlace? ending = Decided(SegmentKind.Ending, slots, songs, between);

        return ending?.Starts < opening?.Ends ? [] : [.. new[] { opening, ending }.OfType<ThemePlace>().Select(around.UpToTheEdgesBeside)];
    }

    private static IReadOnlyList<ThemePlace> BetweenDigitalSilences(IReadOnlyList<ThemePlace> slots, IReadOnlyList<CatalogHeard> catalog, ThemeSurroundings around)
    {
        ILookup<SegmentKind, ThemePlace> parts = ThemesBySong.Parts(catalog).ToLookup(part => part.Kind);

        return [.. slots.Where(place => around.IsBetweenDigitalSilences(place) && (!parts.Contains(place.Kind) || parts[place.Kind].Any(place.HoldsMostOf)))];
    }

    private static ThemePlace? Decided(SegmentKind kind, IReadOnlyList<ThemePlace> slots, IReadOnlyList<ThemePlace> songs, IReadOnlyList<ThemePlace> between)
    {
        ThemePlace[] lasting = [.. slots.Where(place => place.Kind == kind)];
        ThemePlace[] heard = [.. songs.Where(place => place.Kind == kind)];

        if (heard.Length > 0)
        {
            return TheOnlyOne([.. lasting.Where(place => heard.Any(place.HoldsMostOf))]) ?? TheOnlyOne(heard);
        }

        ThemePlace? left = TheOnlyOne(lasting) ?? TheOnlyOne([.. between.Where(place => place.Kind == kind)]);

        return left is null ? null : lasting.First(left.IsTheSamePlaceAs);
    }

    private static ThemePlace? TheOnlyOne(IReadOnlyList<ThemePlace> places)
        => places.Count > 0 && places.All(place => places.All(place.IsTheSamePlaceAs)) ? places[0] : null;
}
