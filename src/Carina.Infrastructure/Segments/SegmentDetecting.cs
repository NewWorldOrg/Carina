using Carina.Domain.Recordings;
using Carina.Domain.Segments;

namespace Carina.Infrastructure.Segments;

public sealed record DetectionInputs(SegmentEvidence Evidence, SegmentContext Context);

public sealed class SegmentDetecting(
    IDetectionWorklist worklist,
    SegmentContextDomainService context,
    NextProgrammeDomainService following,
    LowestPriorityScheduler lowest)
{
    public static readonly IReadOnlyList<LearningDataKind> Readings =
    [
        LearningDataKind.Loudness,
        LearningDataKind.SoundFingerprints,
        LearningDataKind.ChannelDifferences,
        LearningDataKind.FrameLights,
        LearningDataKind.CornerOutlines,
        LearningDataKind.CaptionPresence,
        LearningDataKind.CaptionLines,
    ];

    public async Task<IReadOnlyList<LearningDataPart>> PartsAsync(LearningExtraction record, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(record);

        return await worklist.PartsAsync(record.RecordingId, Readings, cancellationToken);
    }

    public async Task<DetectionInputs> GatherAsync(LearningExtraction record, CancellationToken cancellationToken)
        => await GatherAsync(record, await PartsAsync(record, cancellationToken), cancellationToken);

    public async Task<RecordingDetection> DetectAsync(
        LearningExtraction record,
        IReadOnlyList<LearningDataPart> parts,
        SegmentModelVersion version,
        DateTime at,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(parts);
        ArgumentNullException.ThrowIfNull(version);

        ExtractionVersion extracted = record.Version
            ?? throw new ArgumentException("A recording is detected from data taken out with a version of the extraction.", nameof(record));
        DetectionInputs inputs = await GatherAsync(record, parts, cancellationToken);
        SegmentDetection detection = await lowest.Run(() => SegmentDetector.Detect(inputs.Evidence, inputs.Context, version.Model), cancellationToken);

        return RecordingDetection.Of(record.RecordingId, version.Number, detection, extracted.Number, at, at);
    }

    private async Task<DetectionInputs> GatherAsync(LearningExtraction record, IReadOnlyList<LearningDataPart> parts, CancellationToken cancellationToken)
    {
        string? next = await following.NameAsync(record.Programme, cancellationToken);
        CommonLetterPairs common = next is null ? CommonLetterPairs.None : await following.CommonPairsAsync(record.Programme, cancellationToken);
        SegmentContext known = await context.OfAsync(record, cancellationToken) with { NextProgrammeName = next, CommonPairs = common };
        SegmentEvidence evidence = await lowest.Run(() => SegmentEvidence.Of(parts, record.ReadThrough, record.Gaps), cancellationToken);

        return new DetectionInputs(evidence, known);
    }
}
