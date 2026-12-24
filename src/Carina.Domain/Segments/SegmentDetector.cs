namespace Carina.Domain.Segments;

public static class SegmentDetector
{
    public static SegmentDetection Detect(SegmentEvidence evidence, SegmentContext context, AdoptedModel? learned)
    {
        ArgumentNullException.ThrowIfNull(evidence);
        ArgumentNullException.ThrowIfNull(context);

        RuledRecording ruled = RuledRecording.Of(evidence, context);
        IReadOnlyList<ThemePlace> themes = learned is null ? ruled.Themes : [.. ruled.Themes, .. LearnedThemes.Of(evidence, context, ruled, learned)];

        return SegmentDetection.Judged(
            SegmentRules.Spans(ruled.Adverts.Stretches, themes, evidence.Length),
            evidence.Length,
            BoundaryCandidates.Snaps(ruled.Candidates),
            ruled.Adverts.ProgrammeFrom);
    }
}
