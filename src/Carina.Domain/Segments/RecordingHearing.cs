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

    public static bool IsAwaited(RecordingDetection? detection, RecordingHearing? hearing, SpeechModelInUse inUse, bool triedAgain)
    {
        ArgumentNullException.ThrowIfNull(inUse);

        return detection is { RulesVersion: >= SegmentRules.Version }
               && (hearing is null || (inUse.IsChosen && !hearing.Followed(detection, inUse.Model.Name, triedAgain)));
    }

    public static RecordingHearing Finished(
        RecordingId recordingId,
        DateTime detectedAt,
        string model,
        IReadOnlyCollection<HeardWords> heard,
        int failedPlaces,
        DateTime at,
        RecordingHearing? earlier = null)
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
            WordsAt = told > detected || AsksForAnother(earlier, named, heard, detected) ? finished : told,
            FinishedAt = finished,
            DetectedAt = detected,
            FailedPlaces = failedPlaces,
        };
    }

    private bool Followed(RecordingDetection detection, string model, bool triedAgain)
        => RulesVersion >= SegmentRules.Version
           && Model == model
           && DetectedAt == detection.DetectedAt
           && (FailedPlaces is 0 || triedAgain);

    private static bool AsksForAnother(RecordingHearing? earlier, string model, IReadOnlyCollection<HeardWords> heard, DateTime detected)
    {
        if (earlier?.WordsAt > detected)
        {
            return true;
        }

        return earlier?.Model != model && heard.Any(words => words.Place.HasWords && (words.Model == model || words.Model == earlier?.Model));
    }

    private static bool Withdraws(HeardWords words, HeardWords other)
        => other.Model != words.Model && other.Place.HasWords && other.Place.Is(new PlaceToHear(words.Starts, words.Ends, PlaceToHearReason.InAdverts));
}
