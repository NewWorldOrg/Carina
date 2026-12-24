using Carina.Domain.Programmes;

namespace Carina.Domain.Segments;

public static class AnimeGenre
{
    private const int AnimeKind = 7;

    private const int FilmKind = 6;

    private const int AnimeFilmSort = 2;

    public static bool Leads(IReadOnlyList<ProgrammeGenre> genres)
    {
        ArgumentNullException.ThrowIfNull(genres);

        return genres is [{ Kind: AnimeKind }, ..];
    }

    public static bool IsPossible(IReadOnlyList<ProgrammeGenre> genres)
    {
        ArgumentNullException.ThrowIfNull(genres);

        return genres.Count is 0 || genres.Any(genre => genre is { Kind: AnimeKind } or { Kind: FilmKind, Sort: AnimeFilmSort });
    }
}
