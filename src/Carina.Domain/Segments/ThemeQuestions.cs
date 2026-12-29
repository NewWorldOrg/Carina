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

        ILookup<bool, ThemePlace> themes = RuledRecording.Of(evidence, context).Themes.ToLookup(place => place.IsByCaption);
        ThemePlace[] decided = [.. themes[false]];
        RuledRecording alone = RuledRecording.Of(evidence, context.WithoutOtherEpisodes());
        ILookup<SegmentKind, ThemeCandidate> candidates = ThemeCandidates.Find(evidence, alone.Around).ToLookup(candidate => candidate.Place.Kind);

        return
        [
            .. LearnedThemes.Kinds.Select(kind => new ThemeQuestion(recording, kind, [.. candidates[kind]])
            {
                Decided = decided.FirstOrDefault(place => place.Kind == kind),
                IsDecidedByOtherEpisodes = decided.Any(place => place.Kind == kind) && !alone.Themes.Any(place => place.Kind == kind && !place.IsByCaption),
                IsDecidedByCaptions = themes[true].Any(place => place.Kind == kind),
                Viewed = themes[true].Any(place => place.Kind == kind) ? [] : ViewedThemes.Of(kind, [.. candidates[kind]], actions, seeks),
            }),
        ];
    }
}
