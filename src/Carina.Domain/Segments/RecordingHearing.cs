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
        int failedPlaces,
        DateTime at)
    {
        ArgumentNullException.ThrowIfNull(recordingId);
        ArgumentNullException.ThrowIfNull(heard);
        ArgumentOutOfRangeException.ThrowIfNegative(failedPlaces);

        DateTime finished = UtcTimes.Required(at, nameof(at));
        DateTime detected = UtcTimes.Required(detectedAt, nameof(detectedAt));
        string named = HeardWords.Named(model);
        DateTime? told = heard
            .Where(words => words.Model == named && (words.Place.HasWords || heard.Any(other => Withdraws(words, other))))
            .Select(words => (DateTime?)words.HeardAt)
            .Max();

        return new RecordingHearing
        {
            RecordingId = recordingId,
            RulesVersion = SegmentRules.Version,
            Model = named,
            WordsAt = told > detected ? finished : told,
            FinishedAt = finished,
            DetectedAt = detected,
            FailedPlaces = failedPlaces,
        };
    }

    private static bool Withdraws(HeardWords words, HeardWords other)
        => other.Model != words.Model && other.Place.HasWords && other.Place.Is(new PlaceToHear(words.Starts, words.Ends, PlaceToHearReason.InAdverts));
}
