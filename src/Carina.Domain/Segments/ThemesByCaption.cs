namespace Carina.Domain.Segments;

public static class ThemesByCaption
{
    public const double LeastReadable = 0.92;

    public const int FewestSecondsInTheMiddle = 60;

    public static readonly TimeSpan Shortest = TimeSpan.FromSeconds(11.5);

    public static readonly TimeSpan AwayFromAdverts = TimeSpan.FromSeconds(1);

    public static TimeSpan Longest => CatalogKinds.ThemeLongest;

    public static IReadOnlyList<ThemePlace> Find(SegmentEvidence evidence, IReadOnlyList<OtherEpisode> others, ThemeSurroundings around)
    {
        ArgumentNullException.ThrowIfNull(evidence);
        ArgumentNullException.ThrowIfNull(others);
        ArgumentNullException.ThrowIfNull(around);

        if (evidence.CaptionLines.IsEmpty || around.Logo is not { } logo || !IsReadable(logo, around))
        {
            return [];
        }

        return
        [
            .. CaptionedSongs.Of(evidence, logo, around)
                .Select(song => AsATheme(FilmOf(song, evidence, around), logo, around) is { } theme ? theme with { Voices = [.. song.Unsung, .. VoicesOver(theme, song.Sung)] } : null)
                .OfType<ThemePlace>(),
        ];

        IReadOnlyList<SoundSpan> VoicesOver(ThemePlace theme, SoundSpan sung)
        {
            ThemePlace song = theme with { Ends = theme.Ends < sung.Ends ? theme.Ends : sung.Ends };

            return EpisodeVoice.In(evidence, song, SongsElsewhere.Of(evidence, song, others));
        }
    }

    private static bool IsReadable(LogoSeconds logo, ThemeSurroundings around)
    {
        TimeSpan from = around.Programme.Starts + ProgrammeSpan.ThemesWithin;
        TimeSpan to = around.Programme.Ends - ProgrammeSpan.ThemesWithin;
        bool[] middle = [.. logo.Shown.Where((_, second) => IsInTheMiddle(TimeSpan.FromSeconds(second)))];

        return middle.Length >= FewestSecondsInTheMiddle && middle.Count(shown => shown) / (double)middle.Length >= LeastReadable;

        bool IsInTheMiddle(TimeSpan at)
            => at >= from && at <= to && !around.Stretches.Any(advert => at >= advert.Starts - AwayFromAdverts && at <= advert.Ends + AwayFromAdverts);
    }

    private static ThemePlace FilmOf(CaptionedSong song, SegmentEvidence evidence, ThemeSurroundings around)
    {
        ThemePlace film = new(SegmentKind.Programme, song.Starts, song.Ends) { IsByCaption = true };
        ThemePlace bare = SponsorPictures.TakenOff(evidence, film);
        ThemePlace fitted = around.UpToTheEdgesBeside(bare with
        {
            Starts = bare.Starts > film.Starts ? bare.Starts : film.Starts,
            Ends = bare.Ends < film.Ends ? bare.Ends : film.Ends,
        });

        return fitted with
        {
            Starts = fitted.Starts < film.Starts && fitted.Starts < song.Unspoken.Starts ? film.Starts : fitted.Starts,
            Ends = WhileNobodySpeaks(fitted.Ends),
            SlotEnds = WhileNobodySpeaks(fitted.SlotEnds),
        };

        TimeSpan WhileNobodySpeaks(TimeSpan ends) => ends > film.Ends && ends > song.Unspoken.Ends ? film.Ends : ends;
    }

    private static ThemePlace? AsATheme(ThemePlace film, LogoSeconds logo, ThemeSurroundings around)
        => film.Ends - film.Starts >= Shortest
            && film.Ends - film.Starts <= Longest
            && logo.IsGone(film.Starts, film.Ends, SongEdges.LeastGone)
            && !around.ReachesIntoAdverts(film)
            && !around.ReachesIntoAnnouncements(film)
            && around.ThemeAt(film.Starts, film.Ends) is { } kind
                ? film with { Kind = kind }
                : null;
}
