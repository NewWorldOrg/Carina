namespace Carina.Domain.Segments;

public static class SegmentDetector
{
    public static SegmentDetection Detect(SegmentEvidence evidence, SegmentContext context, AdoptedModel? learned)
    {
        ArgumentNullException.ThrowIfNull(evidence);
        ArgumentNullException.ThrowIfNull(context);

        RuledRecording ruled = RuledRecording.Of(evidence, context);
        IReadOnlyList<ThemePlace> answered = learned is null ? [] : LearnedThemes.Of(evidence, context, ruled, learned);
        ThemePlace[] themes = [.. ruled.Themes.Select(theme => theme.WithoutVoices()).OfType<ThemePlace>(), .. answered];

        return SegmentDetection.Judged(
            SegmentRules.Spans(ruled.Adverts.Stretches, themes, evidence.Length),
            evidence.Length,
            BoundaryCandidates.Snaps(ruled.Candidates),
            ruled.Adverts.ProgrammeFrom);
    }
}
