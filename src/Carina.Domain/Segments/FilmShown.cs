namespace Carina.Domain.Segments;

public sealed record EpisodeShowing(OtherEpisode Episode, FilmInBoth Film);

public sealed record FilmsOfAnEpisode(OtherEpisode Episode, IReadOnlyList<FilmInBoth> NearTheEdge, bool AreAny, bool TellAlone, bool IsRecorded);

public sealed record FilmShown(TimeSpan Starts, TimeSpan Ends, IReadOnlyList<EpisodeShowing> Episodes, ThemePlace? Song)
{
    public static IEnumerable<FilmShown> MostShownFirst(IReadOnlyList<FilmsOfAnEpisode> episodes, IReadOnlyList<ThemePlace> songs, TimeSpan shortest)
    {
        ArgumentNullException.ThrowIfNull(episodes);
        ArgumentNullException.ThrowIfNull(songs);

        FilmsOfAnEpisode[] telling = [.. episodes.Where(episode => episode.IsRecorded || episode.NearTheEdge.Count > 0)];
        int needed = telling is [{ TellAlone: true }] ? 1 : ThemesByFilm.EpisodesShowingIt;

        return episodes
            .SelectMany(episode => episode.NearTheEdge)
            .Select(film => (Film: film, Alike: AlikeIn(episodes, film), Song: songs.FirstOrDefault(song => song.HoldsMostOf(new ThemePlace(song.Kind, film.Starts, film.Ends)))))
            .Where(found => found.Song is not null || (found.Alike.Length >= needed && found.Film.Length >= shortest))
            .OrderByDescending(found => found.Song is not null)
            .ThenByDescending(found => found.Alike.Length)
            .ThenByDescending(found => found.Film.Length)
            .Select(found => AsFarAsHalfShowIt(found.Alike, found.Song));
    }

    private static EpisodeShowing[] AlikeIn(IReadOnlyList<FilmsOfAnEpisode> episodes, FilmInBoth film)
        => [.. episodes.SelectMany(episode => episode.NearTheEdge.Where(film.IsMostly).Take(1).Select(alike => new EpisodeShowing(episode.Episode, alike)))];

    private static FilmShown AsFarAsHalfShowIt(EpisodeShowing[] episodes, ThemePlace? song)
    {
        int half = (episodes.Length - 1) / 2;

        return new FilmShown(
            episodes.Select(episode => episode.Film.Starts).Order().ElementAt(half),
            episodes.Select(episode => episode.Film.Ends).OrderDescending().ElementAt(half),
            episodes,
            song);
    }
}
