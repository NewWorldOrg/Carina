using Carina.Domain.Base;
using Carina.Domain.Recordings;

namespace Carina.Domain.Segments;

public sealed class RecordingHearing
{
    private RecordingHearing()
    {
    }

    public RecordingId RecordingId { get; private set; } = null!;

    public int RulesVersion { get; private set; }

    public string Model { get; private set; } = string.Empty;

    public DateTime? WordsAt { get; private set; }

    public DateTime FinishedAt { get; private set; }

    public DateTime DetectedAt { get; private set; }

    public int FailedPlaces { get; private set; }

    public static bool IsAwaited(RecordingDetection? detection, RecordingHearing? hearing, string model, bool triedAgain)
        => detection is { RulesVersion: >= SegmentRules.Version }
           && (hearing is null
               || hearing.RulesVersion < SegmentRules.Version
               || hearing.Model != model
               || hearing.DetectedAt != detection.DetectedAt
               || (hearing.FailedPlaces > 0 && !triedAgain));

    public static RecordingHearing Finished(
        RecordingId recordingId,
        DateTime detectedAt,
        string model,
        IReadOnlyCollection<HeardWords> heard,
        bool heardWordsNow,
        int failedPlaces,
        DateTime at)
    {
        ArgumentNullException.ThrowIfNull(recordingId);
        ArgumentNullException.ThrowIfNull(heard);
        ArgumentOutOfRangeException.ThrowIfNegative(failedPlaces);

        DateTime finished = UtcTimes.Required(at, nameof(at));
        DateTime? earlier = heard.Where(words => words.Place.HasWords).Select(words => (DateTime?)words.HeardAt).Max();

        return new RecordingHearing
        {
            RecordingId = recordingId,
            RulesVersion = SegmentRules.Version,
            Model = HeardWords.Named(model),
            WordsAt = heardWordsNow ? finished : earlier,
            FinishedAt = finished,
            DetectedAt = UtcTimes.Required(detectedAt, nameof(detectedAt)),
            FailedPlaces = failedPlaces,
        };
    }
}
