using Carina.Domain.Segments;

namespace Carina.Domain.Tests.Unit.Segments;

internal static class ModelDetection
{
    public static SegmentDetection Of(SegmentEvidence evidence, SegmentContext context, SegmentModel model)
        => SegmentDetector.DetectByModel(SegmentDetector.Read(evidence, context, model.Thresholds), model);
}
