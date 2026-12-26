using Carina.Domain.Base;
using Carina.Domain.Recordings;

namespace Carina.Domain.Segments;

public sealed class HeardWords
{
    public const int ModelMaxLength = 128;

    private HeardWords()
    {
    }

    public RecordingId RecordingId { get; private set; } = null!;

    public TimeSpan Starts { get; private set; }

    public TimeSpan Ends { get; private set; }

    public string Model { get; private set; } = string.Empty;

    public string Text { get; private set; } = string.Empty;

    public DateTime HeardAt { get; private set; }

    public HeardPlace Place => new(Starts, Ends, Text);

    public static HeardWords Of(RecordingId recordingId, PlaceToHear place, string model, string text, DateTime at)
    {
        ArgumentNullException.ThrowIfNull(recordingId);
        ArgumentNullException.ThrowIfNull(place);

        HeardPlace heard = new(place.Starts, place.Ends, text);

        return new HeardWords
        {
            RecordingId = recordingId,
            Starts = heard.Starts,
            Ends = heard.Ends,
            Model = Named(model),
            Text = heard.Text,
            HeardAt = UtcTimes.Required(at, nameof(at)),
        };
    }

    public static string Named(string model)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(model);

        return model.Length <= ModelMaxLength
            ? model
            : throw new ArgumentException($"The name of a model is kept in at most {ModelMaxLength} characters.", nameof(model));
    }
}
