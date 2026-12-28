using Carina.Domain.Base;
using Carina.Domain.Recordings;

namespace Carina.Domain.Segments;

public sealed class SponsorSighting
{
    private SponsorSighting()
    {
    }

    public RecordingId RecordingId { get; private set; } = null!;

    public TimeSpan Starts { get; private set; }

    public TimeSpan Ends { get; private set; }

    public int ReaderVersion { get; private set; }

    public bool ShowsSponsors { get; private set; }

    public DateTime SeenAt { get; private set; }

    public SeenPlace Place => new(Starts, Ends, ShowsSponsors);

    public static SponsorSighting Of(RecordingId recordingId, PlaceToSee place, int readerVersion, bool showsSponsors, DateTime at)
    {
        ArgumentNullException.ThrowIfNull(recordingId);
        ArgumentNullException.ThrowIfNull(place);
        ArgumentOutOfRangeException.ThrowIfLessThan(readerVersion, 1);

        SeenPlace seen = new(place.Starts, place.Ends, showsSponsors);

        return new SponsorSighting
        {
            RecordingId = recordingId,
            Starts = seen.Starts,
            Ends = seen.Ends,
            ReaderVersion = readerVersion,
            ShowsSponsors = seen.ShowsSponsors,
            SeenAt = UtcTimes.Required(at, nameof(at)),
        };
    }
}
