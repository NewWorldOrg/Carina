using Carina.Domain.Programmes;

namespace Carina.Domain.Segments;

public sealed record SegmentContext
{
    public SegmentContext(
        TimeSpan? programmeStarts,
        TimeSpan? programmeEnds,
        IReadOnlyList<ProgrammeGenre> genres,
        IReadOnlyList<CatalogHeard> catalog)
    {
        ArgumentNullException.ThrowIfNull(genres);
        ArgumentNullException.ThrowIfNull(catalog);

        if (programmeEnds <= programmeStarts)
        {
            throw new ArgumentException("A programme ends after it starts.", nameof(programmeEnds));
        }

        ProgrammeStarts = programmeStarts;
        ProgrammeEnds = programmeEnds;
        Genres = [.. genres];
        Catalog = [.. catalog.OrderBy(heard => heard.Starts).ThenBy(heard => heard.Ends)];
    }

    public TimeSpan? ProgrammeStarts { get; }

    public TimeSpan? ProgrammeEnds { get; }

    public IReadOnlyList<ProgrammeGenre> Genres { get; }

    public IReadOnlyList<CatalogHeard> Catalog { get; }

    public IReadOnlyList<OtherEpisode> Others { get; init; } = [];

    public string ProgrammeName { get; init; } = string.Empty;

    public string? NextProgrammeName { get; init; }

    public CommonLetterPairs CommonPairs { get; init; } = CommonLetterPairs.None;

    public IReadOnlyList<HeardPlace> Heard { get; init; } = [];

    public IReadOnlyList<SeenPlace> Seen { get; init; } = [];

    public bool MayBeAnime => AnimeGenre.IsPossible(Genres);

    public bool IsAnime => AnimeGenre.Leads(Genres);

    public SegmentContext WithoutOtherEpisodes()
        => new(ProgrammeStarts, ProgrammeEnds, Genres, [.. Catalog.Where(heard => heard.Kind is not (SegmentKind.Opening or SegmentKind.Ending))])
        {
            ProgrammeName = ProgrammeName,
            NextProgrammeName = NextProgrammeName,
            CommonPairs = CommonPairs,
            Heard = Heard,
            Seen = Seen,
        };

    public string TextAt(PlaceToHear place)
    {
        ArgumentNullException.ThrowIfNull(place);

        return Heard
            .Where(heard => heard.Is(place))
            .MinBy(heard => (heard.Starts - place.Starts).Duration() + (heard.Ends - place.Ends).Duration())?
            .Text ?? string.Empty;
    }

    public bool ShowsSponsorsAt(PlaceToSee place)
    {
        ArgumentNullException.ThrowIfNull(place);

        return Seen
            .Where(seen => seen.Is(place))
            .MinBy(seen => (seen.Starts - place.Starts).Duration() + (seen.Ends - place.Ends).Duration())?
            .ShowsSponsors is true;
    }

    public static SegmentContext Of(ProgrammeCopy programme, IReadOnlyList<CatalogHeard> catalog)
    {
        ArgumentNullException.ThrowIfNull(programme);

        return new SegmentContext(
            programme.ProgrammeStartsAt - programme.RecordingStartedAt,
            programme.ProgrammeEndsAt - programme.RecordingStartedAt,
            programme.Genres,
            catalog)
        {
            ProgrammeName = programme.Name,
        };
    }
}
