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

    public static RecordingHearing Finished(
        RecordingId recordingId,
        string model,
        IReadOnlyCollection<HeardWords> heard,
        bool heardWordsNow,
        DateTime at)
    {
        ArgumentNullException.ThrowIfNull(recordingId);
        ArgumentNullException.ThrowIfNull(heard);

        DateTime finished = UtcTimes.Required(at, nameof(at));
        DateTime? earlier = heard.Where(words => words.Place.HasWords).Select(words => (DateTime?)words.HeardAt).Max();

        return new RecordingHearing
        {
            RecordingId = recordingId,
            RulesVersion = SegmentRules.Version,
            Model = HeardWords.Named(model),
            WordsAt = heardWordsNow ? finished : earlier,
            FinishedAt = finished,
        };
    }
}
