namespace Carina.Domain.Segments;

public static class ThemesByFilm
{
    public const int EpisodesShowingIt = 2;

    public const double MostOfTheProgramme = 0.25;

    public const double QuietDbfs = -50;

    public const int MostPicturesBeforeTheTheme = 3;

    public static readonly TimeSpan Shortest = TimeSpan.FromSeconds(20);

    public static readonly TimeSpan ShortestEnding = TimeSpan.FromSeconds(40);

    public static readonly TimeSpan LongestTitle = TimeSpan.FromSeconds(16);

    public static readonly TimeSpan SongBeside = TimeSpan.FromSeconds(5);

    public static readonly TimeSpan ShortestQuiet = TimeSpan.FromSeconds(0.3);

    private static readonly SegmentKind[] Kinds = [SegmentKind.Opening, SegmentKind.Ending];

    public static TimeSpan Longest => CatalogKinds.ThemeLongest;

    public static TimeSpan LongestQuiet => AdvertsByLength.LongestCut;

    public static IReadOnlyList<ThemePlace> Find(SegmentEvidence evidence, IReadOnlyList<OtherEpisode> others, IReadOnlyList<ThemePlace> songs, ThemeSurroundings around)
    {
        ArgumentNullException.ThrowIfNull(evidence);
        ArgumentNullException.ThrowIfNull(others);
        ArgumentNullException.ThrowIfNull(songs);
        ArgumentNullException.ThrowIfNull(around);

        List<EpisodeCompared> episodes = EachStoryOnce(others
            .Select(other => new EpisodeCompared(other, Kinds.ToDictionary(kind => kind, kind => FilmsIn(other, kind, evidence, around))))
            .Where(episode => !episode.ShowsAFilm || !StoryFilms.AreOne(evidence.Frames, episode.Episode.Frames.Span)));

        return [.. Kinds.Select(Theme).OfType<ThemePlace>()];

        ThemePlace? Theme(SegmentKind kind)
        {
            TimeSpan shortest = kind is SegmentKind.Ending ? ShortestEnding : Shortest;

            (FilmShown film, ThemePlace? theme) = FilmShown
                .MostShownFirst([.. episodes.Select(episode => episode.Films[kind])], [.. songs.Where(song => song.Kind == kind)], shortest)
                .Select(shown => (Shown: shown, Place: PlaceOf(kind, shown)))
                .FirstOrDefault(film => film.Place.Ends - film.Place.Starts >= (film.Shown.Song is null ? shortest : Shortest));

            return theme is not null && IsNoLongerThanATheme(theme.Ends - theme.Starts, around.Programme)
                ? theme with { Voices = EpisodeVoice.In(evidence, theme, film.Episodes) }
                : null;
        }

        ThemePlace PlaceOf(SegmentKind kind, FilmShown shown)
            => WithoutWhatStartsTheProgramme(WithItsSong(SponsorPictures.TakenOff(evidence, new ThemePlace(kind, shown.Starts, shown.Ends)), shown.Song), evidence, around.ProgrammeFrom);
    }

    private static List<EpisodeCompared> EachStoryOnce(IEnumerable<EpisodeCompared> episodes)
    {
        List<EpisodeCompared> kept = [];

        foreach (EpisodeCompared episode in episodes.OrderByDescending(episode => episode.Episode.Frames.Length).Where(episode => !kept.Exists(episode.TellsTheStoryOf)))
        {
            kept.Add(episode);
        }

        return kept;
    }

    private static FilmsOfAnEpisode FilmsIn(OtherEpisode other, SegmentKind kind, SegmentEvidence evidence, ThemeSurroundings around)
    {
        IReadOnlyList<FilmInBoth> films = FilmsInBoth.Find(PartFor(kind, evidence.Frames, around.Programme), PartFor(kind, other.Frames.Span, other.Programme), around.Stretches);
        FilmInBoth[] scenes = [.. films.Where(film => film.Length > LongestTitle && around.Programme.ThemeAt(film.Starts, film.Ends, around.Programme.Length) == kind)];
        bool isAnotherCut = scenes.Any(scene => scene.Length > Longest || scenes.Any(scene.IsApartFrom));
        bool isAsLong = other.Programme.IsShort == around.Programme.IsShort;

        return new FilmsOfAnEpisode(
            other,
            [.. films.Where(film => film.Length <= Longest && IsAt(kind, film.Starts, film.Ends, around.Programme) && IsAt(kind, film.Starts + film.Later, film.Ends + film.Later, other.Programme))],
            films.Count > 0,
            isAsLong && !isAnotherCut,
            isAsLong && IsRecorded(kind, other));
    }

    private static bool IsRecorded(SegmentKind kind, OtherEpisode episode)
    {
        ReadOnlySpan<PlacedFrame> frames = episode.Frames.Span;
        (TimeSpan from, TimeSpan to) = episode.Programme.ThemesLieIn(kind);

        return frames.Length > 0 && frames[0].At <= from && frames[^1].At >= to;
    }

    private static FilmTrack PartFor(SegmentKind kind, ReadOnlySpan<PlacedFrame> frames, ProgrammeSpan programme)
    {
        (TimeSpan from, TimeSpan to) = programme.PartFor(kind, Longest);

        return FilmTrack.Of(frames, from, to);
    }

    private static bool IsAt(SegmentKind kind, TimeSpan starts, TimeSpan ends, ProgrammeSpan programme) => programme.ThemeAt(starts, ends, programme.FilmsWithin) == kind;

    private static ThemePlace WithItsSong(ThemePlace film, ThemePlace? song)
    {
        if (song is null)
        {
            return film;
        }

        TimeSpan starts = (song.Starts - film.Starts).Duration() <= SongBeside ? song.Starts : film.Starts;

        return film.Ends > song.Ends || song.EndsOff(film.Ends) <= SongBeside ? song with { Starts = starts } : film with { Starts = starts };
    }

    private static ThemePlace WithoutWhatStartsTheProgramme(ThemePlace film, SegmentEvidence evidence, TimeSpan? programmeFrom)
    {
        IReadOnlyList<QuietStretch> quiets = evidence.Quiets(QuietDbfs, ShortestQuiet, LongestQuiet);
        IEnumerable<TimeSpan> starts = evidence.Changes(SponsorPictures.HardChange)
            .Select(change => change.At)
            .Where(at => at - film.Starts > ThemePlace.SameWithin && MayEndATitleOrSponsors(at - programmeFrom))
            .Select(at => SponsorPictures.EndOfTheRowAt(evidence, at) ?? (quiets.Any(quiet => ThemesByLength.IsIn(at, quiet)) ? at : film.Starts));

        return film with { Starts = starts.Append(film.Starts).Max() };
    }

    private static bool MayEndATitleOrSponsors(TimeSpan? afterTheProgrammesStart)
        => Enumerable.Range(1, MostPicturesBeforeTheTheme).Any(pictures => (afterTheProgrammesStart - (SponsorPictures.Each * pictures))?.Duration() <= SponsorPictures.EachWithin);

    private static bool IsNoLongerThanATheme(TimeSpan length, ProgrammeSpan programme) => length <= Longest && length <= programme.Length * MostOfTheProgramme;

    private sealed record EpisodeCompared(OtherEpisode Episode, Dictionary<SegmentKind, FilmsOfAnEpisode> Films)
    {
        public bool ShowsAFilm => Films.Values.Any(films => films.AreAny);

        public bool TellsTheStoryOf(EpisodeCompared other) => ShowsAFilm && other.ShowsAFilm && StoryFilms.AreOne(Episode.Frames.Span, other.Episode.Frames.Span);
    }
}
