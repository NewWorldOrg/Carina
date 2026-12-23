using Carina.Domain.Channels;
using Carina.Domain.Programmes;

namespace Carina.Domain.Segments;

public sealed record SegmentContext
{
    public SegmentContext(
        NetworkId networkId,
        ServiceId serviceId,
        string? series,
        TimeSpan? programmeStarts,
        TimeSpan? programmeEnds,
        IReadOnlyList<ProgrammeGenre> genres,
        IReadOnlyList<CatalogHeard> catalog,
        IReadOnlyList<PastEpisode> past)
    {
        ArgumentNullException.ThrowIfNull(networkId);
        ArgumentNullException.ThrowIfNull(serviceId);
        ArgumentNullException.ThrowIfNull(genres);
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(past);

        if (programmeEnds <= programmeStarts)
        {
            throw new ArgumentException("A programme ends after it starts.", nameof(programmeEnds));
        }

        NetworkId = networkId;
        ServiceId = serviceId;
        Series = series;
        ProgrammeStarts = programmeStarts;
        ProgrammeEnds = programmeEnds;
        Genres = [.. genres];
        Catalog = [.. catalog.OrderBy(heard => heard.Starts).ThenBy(heard => heard.Ends)];
        Past = [.. past];
    }

    public NetworkId NetworkId { get; }

    public ServiceId ServiceId { get; }

    public string? Series { get; }

    public TimeSpan? ProgrammeStarts { get; }

    public TimeSpan? ProgrammeEnds { get; }

    public IReadOnlyList<ProgrammeGenre> Genres { get; }

    public IReadOnlyList<CatalogHeard> Catalog { get; }

    public IReadOnlyList<PastEpisode> Past { get; }

    public string Station => SegmentModel.StationKey(NetworkId, ServiceId);

    public bool MayBeAnime => Genres.Count is 0 || Genres.Any(genre => genre is { Kind: 7 } or { Kind: 6, Sort: 2 });

    public SegmentContext Hearing(IReadOnlyList<CatalogHeard> catalog)
        => new(NetworkId, ServiceId, Series, ProgrammeStarts, ProgrammeEnds, Genres, catalog, Past);

    public SegmentContext Remembering(IReadOnlyList<PastEpisode> past)
        => new(NetworkId, ServiceId, Series, ProgrammeStarts, ProgrammeEnds, Genres, Catalog, past);

    public static SegmentContext Of(ProgrammeCopy programme, IReadOnlyList<CatalogHeard> catalog, IReadOnlyList<PastEpisode> past)
    {
        ArgumentNullException.ThrowIfNull(programme);

        return new SegmentContext(
            programme.NetworkId,
            programme.ServiceId,
            SeriesNames.Of(programme.SeriesName ?? programme.Name),
            programme.ProgrammeStartsAt - programme.RecordingStartedAt,
            programme.ProgrammeEndsAt - programme.RecordingStartedAt,
            programme.Genres,
            catalog,
            past);
    }
}
