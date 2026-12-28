using Carina.Domain.Base;
using Carina.Domain.Recordings;

namespace Carina.Domain.Segments;

public sealed class RecordingSighting
{
    private RecordingSighting()
    {
    }

    public RecordingId RecordingId { get; private set; } = null!;

    public int RulesVersion { get; private set; }

    public int ReaderVersion { get; private set; }

    public DateTime? LettersAt { get; private set; }

    public DateTime FinishedAt { get; private set; }

    public DateTime DetectedAt { get; private set; }

    public int FailedPlaces { get; private set; }

    public static bool IsAwaited(RecordingDetection? detection, RecordingSighting? sighting, int readerVersion, bool triedAgain)
        => detection is { RulesVersion: >= SegmentRules.Version }
           && (sighting is null
               || sighting.RulesVersion < SegmentRules.Version
               || sighting.ReaderVersion != readerVersion
               || sighting.DetectedAt != detection.DetectedAt
               || (sighting.FailedPlaces > 0 && !triedAgain));

    public static RecordingSighting Finished(RecordingId recordingId, DateTime detectedAt, IReadOnlyCollection<SponsorSighting> seen, int failedPlaces, DateTime at)
    {
        ArgumentNullException.ThrowIfNull(recordingId);
        ArgumentNullException.ThrowIfNull(seen);
        ArgumentOutOfRangeException.ThrowIfNegative(failedPlaces);

        DateTime finished = UtcTimes.Required(at, nameof(at));
        DateTime detected = UtcTimes.Required(detectedAt, nameof(detectedAt));
        DateTime? told = seen
            .Where(sighting => sighting.ReaderVersion is SponsorLetters.Version && (sighting.ShowsSponsors || seen.Any(other => Withdraws(sighting, other))))
            .Select(sighting => (DateTime?)sighting.SeenAt)
            .Max();

        return new RecordingSighting
        {
            RecordingId = recordingId,
            RulesVersion = SegmentRules.Version,
            ReaderVersion = SponsorLetters.Version,
            LettersAt = told > detected ? finished : told,
            FinishedAt = finished,
            DetectedAt = detected,
            FailedPlaces = failedPlaces,
        };
    }

    private static bool Withdraws(SponsorSighting sighting, SponsorSighting other)
        => other.ReaderVersion is not SponsorLetters.Version && other.ShowsSponsors && other.Place.Is(new PlaceToSee(sighting.Starts, sighting.Ends));
}
