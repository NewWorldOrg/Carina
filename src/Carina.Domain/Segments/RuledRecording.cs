namespace Carina.Domain.Segments;

public sealed record RuledRecording(IReadOnlyList<BoundaryCandidate> Candidates, AdvertRules Adverts, ThemeSurroundings Around, IReadOnlyList<ThemePlace> Themes)
{
    public static RuledRecording Of(SegmentEvidence evidence, SegmentContext context)
    {
        ArgumentNullException.ThrowIfNull(evidence);
        ArgumentNullException.ThrowIfNull(context);

        IReadOnlyList<BoundaryCandidate> candidates = BoundaryCandidates.Find(evidence, context);
        AdvertRules adverts = AdvertRules.Of(candidates, evidence, context);

        return new RuledRecording(candidates, adverts, ThemeSurroundings.Of(evidence, context, candidates, adverts), ThemeRules.Of(evidence, context, candidates, adverts));
    }
}
