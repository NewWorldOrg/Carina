namespace Carina.Domain.Segments;

public static class ThemeQuestions
{
    public static IReadOnlyList<ThemeQuestion> Of(
        SeriesMember recording,
        SegmentEvidence evidence,
        SegmentContext context,
        IReadOnlyList<ViewerAction> actions,
        IReadOnlyList<ViewerSeek> seeks)
    {
        ArgumentNullException.ThrowIfNull(recording);
        ArgumentNullException.ThrowIfNull(evidence);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(actions);
        ArgumentNullException.ThrowIfNull(seeks);

        if (!context.IsAnime)
        {
            return [];
        }

        IReadOnlyList<ThemePlace> decided = RuledRecording.Of(evidence, context).Themes;
        RuledRecording unheard = RuledRecording.Of(evidence, context.Hearing([.. context.Catalog.Where(heard => heard.Kind is not (SegmentKind.Opening or SegmentKind.Ending))]));
        ILookup<SegmentKind, ThemeCandidate> candidates = ThemeCandidates.Find(evidence, unheard.Around).ToLookup(candidate => candidate.Place.Kind);

        return
        [
            .. LearnedThemes.Kinds.Select(kind => new ThemeQuestion(recording, kind, [.. candidates[kind]])
            {
                Decided = decided.FirstOrDefault(place => place.Kind == kind),
                IsDecidedBySongAlone = decided.Any(place => place.Kind == kind) && unheard.Themes.All(place => place.Kind != kind),
                Viewed = ViewedThemes.Of(kind, [.. candidates[kind]], actions, seeks),
            }),
        ];
    }
}
