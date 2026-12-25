using Carina.Domain.Recordings;
using Carina.Domain.Segments;
using Carina.TestSupport;

namespace Carina.Api.Tests.Support;

internal static class EarlierRules
{
    public static async Task MadeAsync(HeldRecordingDetections detections, RecordingId recording)
    {
        RecordingDetection made = detections.Of(recording)!;

        await detections.KeepAsync(
            RecordingDetection.Rehydrate(
                made.RecordingId,
                made.ModelVersion,
                made.State,
                made.Segments,
                made.CmShare,
                made.Snaps,
                made.ExtractionVersionNumber,
                made.CatalogUntil,
                made.DetectedAt,
                SegmentRules.Version - 1,
                made.ProgrammeFrom),
            CancellationToken.None);
    }
}
