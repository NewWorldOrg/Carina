namespace Carina.Domain.Segments;

public static class ThemeRules
{
    public static IReadOnlyList<ThemePlace> Of(SegmentEvidence evidence, SegmentContext context, IReadOnlyList<BoundaryCandidate> candidates, AdvertRules adverts)
    {
        ArgumentNullException.ThrowIfNull(evidence);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(candidates);
        ArgumentNullException.ThrowIfNull(adverts);

        ThemeSurroundings around = ThemeSurroundings.Of(evidence, context, candidates, adverts);
        IReadOnlyList<ThemePlace> slots = context.MayBeAnime ? ThemesByLength.Find(evidence, around) : [];
        IReadOnlyList<ThemePlace> songs = ThemesBySong.Find(evidence, context.Catalog, around);
        IReadOnlyList<ThemePlace> films = ThemesByFilm.Find(evidence, context.Others, songs, around);
        IReadOnlyList<ThemePlace> between = BetweenDigitalSilences(slots, context.Catalog, around);
        ThemePlace? opening = Decided(SegmentKind.Opening);
        ThemePlace? ending = Decided(SegmentKind.Ending);

        return WithThoseByCaption(ending?.Starts < opening?.Ends ? [] : [.. new[] { opening, ending }.OfType<ThemePlace>().Select(around.UpToTheEdgesBeside)], evidence, context.Others, around);

        ThemePlace? Decided(SegmentKind kind)
        {
            ThemePlace[] lasting = [.. slots.Where(place => place.Kind == kind)];
            ThemePlace[] heard = [.. songs.Where(place => place.Kind == kind)];
            ThemePlace? film = films.FirstOrDefault(place => place.Kind == kind);
            ThemePlace? silent = TheOnlyOne([.. between.Where(place => place.Kind == kind)]);

            if (heard.Length is 0 && film is null)
            {
                return AsMeasured(TheOnlyOne(lasting) ?? silent);
            }

            return TheOnlyOne([.. lasting.Where(place => heard.Any(place.HoldsMostOf) || (film is not null && place.HoldsMostOf(film)))])
                ?? (heard.Length is 0 && film?.Ends - film?.Starts < ThemesBySong.Shortest ? AsMeasured(silent) : null)
                ?? film;

            ThemePlace? AsMeasured(ThemePlace? place) => place is null ? null : lasting.First(place.IsTheSamePlaceAs);
        }
    }

    private static IReadOnlyList<ThemePlace> WithThoseByCaption(IReadOnlyList<ThemePlace> decided, SegmentEvidence evidence, IReadOnlyList<OtherEpisode> others, ThemeSurroundings around)
    {
        SegmentKind[] undecided = [.. LearnedThemes.Kinds.Where(kind => decided.All(place => place.Kind != kind))];

        if (undecided.Length is 0)
        {
            return decided;
        }

        ILookup<SegmentKind, ThemePlace> captioned = ThemesByCaption.Find(evidence, others, around).ToLookup(place => place.Kind);
        ThemePlace[] all = [.. decided.Concat(undecided.Select(kind => TheOnlyOne([.. captioned[kind]])).OfType<ThemePlace>()).OrderBy(place => place.Kind)];

        return all is [{ } opening, { } ending] && ending.Starts < opening.Ends ? decided : all;
    }

    private static IReadOnlyList<ThemePlace> BetweenDigitalSilences(IReadOnlyList<ThemePlace> slots, IReadOnlyList<CatalogHeard> catalog, ThemeSurroundings around)
    {
        ILookup<SegmentKind, ThemePlace> parts = ThemesBySong.Parts(catalog).ToLookup(part => part.Kind);

        return [.. slots.Where(place => around.IsBetweenDigitalSilences(place) && (!parts.Contains(place.Kind) || parts[place.Kind].Any(place.HoldsMostOf)))];
    }

    private static ThemePlace? TheOnlyOne(IReadOnlyList<ThemePlace> places)
        => places.Count > 0 && places.All(place => places.All(place.IsTheSamePlaceAs)) ? places[0] : null;
}
