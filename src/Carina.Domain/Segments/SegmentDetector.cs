namespace Carina.Domain.Segments;

public sealed record RecordingPieces(IReadOnlyList<SegmentPiece> Pieces, IReadOnlyList<TimeSpan> Snaps, TimeSpan Length, string Station, string? Series)
{
    public IReadOnlyList<JoinedPiece> Joined { get; init; } = [];

    public IReadOnlyList<BoundaryCandidate> Candidates { get; init; } = [];

    public TimeSpan? ProgrammeFrom { get; init; }
}

public static class SegmentDetector
{
    public static SegmentDetection Detect(SegmentEvidence evidence, SegmentContext context)
    {
        ArgumentNullException.ThrowIfNull(evidence);
        ArgumentNullException.ThrowIfNull(context);

        IReadOnlyList<BoundaryCandidate> candidates = BoundaryCandidates.Find(evidence, context, SegmentRules.Thresholds);
        AdvertRules adverts = AdvertRules.Of(candidates, evidence, context);
        IReadOnlyList<ThemePlace> themes = ThemeRules.Of(evidence, context, candidates, adverts);

        return SegmentDetection.Judged(
            SegmentRules.Spans(adverts.Stretches, themes, evidence.Length),
            evidence.Length,
            BoundaryCandidates.Snaps(candidates),
            adverts.ProgrammeFrom);
    }

    public static RecordingPieces Read(SegmentEvidence evidence, SegmentContext context, SegmentThresholds thresholds)
    {
        ArgumentNullException.ThrowIfNull(evidence);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(thresholds);

        IReadOnlyList<BoundaryCandidate> candidates = BoundaryCandidates.Find(evidence, context, thresholds);
        AdvertRules adverts = AdvertRules.Of(candidates, evidence, context);
        (IReadOnlyList<SegmentPiece> pieces, IReadOnlyList<JoinedPiece> joined) = SegmentFeatures.Read(candidates, evidence, context, thresholds, adverts);

        return new RecordingPieces(pieces, BoundaryCandidates.Snaps(candidates), evidence.Length, context.Station, context.Series)
        {
            Joined = joined,
            Candidates = candidates,
            ProgrammeFrom = adverts.ProgrammeFrom,
        };
    }

    public static SegmentDetection DetectByModel(RecordingPieces read, SegmentModel model)
    {
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(model);

        SegmentChances[] chances = [.. read.Pieces.Select(piece => model.Chances(piece.Features, read.Station, read.Series))];
        SegmentChances[] joined = [.. read.Joined.Select(piece => model.Chances(piece.Piece.Features, read.Station, read.Series))];

        return SegmentDetection.Judged(
            SegmentSequence.Decided(read.Pieces, chances, read.Joined, joined, read.Length, model.Thresholds),
            read.Length,
            read.Snaps,
            read.ProgrammeFrom);
    }
}
