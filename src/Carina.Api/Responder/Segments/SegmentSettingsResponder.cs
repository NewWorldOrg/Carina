using Carina.Api.Services;

namespace Carina.Api.Responder.Segments;

public sealed record SegmentSettingsResponder(double SkipThreshold, DateTime? SkipThresholdChangedAt, string SpeechModel)
{
    public static SegmentSettingsResponder Of(SegmentSettingsInForce settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        return new SegmentSettingsResponder(settings.Standing.SkipThreshold, settings.Standing.SkipThresholdChangedAt, settings.SpeechModel.Id.Value);
    }
}
