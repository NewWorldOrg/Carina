namespace Carina.Domain.Segments;

public static class LearnedThemes
{
    public const double LeastChance = 0.5;

    public const double MostChance = 0.99;

    public static readonly IReadOnlyList<SegmentKind> Kinds = [SegmentKind.Opening, SegmentKind.Ending];

    public static IReadOnlyList<ThemePlace> Of(SegmentEvidence evidence, SegmentContext context, RuledRecording ruled, AdoptedModel adopted)
    {
        ArgumentNullException.ThrowIfNull(evidence);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(ruled);
        ArgumentNullException.ThrowIfNull(adopted);

        SegmentKind[] undecided = [.. adopted.Kinds.Where(kind => ruled.Themes.All(place => place.Kind != kind))];

        if (!context.IsAnime || undecided.Length is 0)
        {
            return [];
        }

        ILookup<SegmentKind, ThemeCandidate> candidates = ThemeCandidates.Find(evidence, ruled.Around).ToLookup(candidate => candidate.Place.Kind);
        ThemePlace[] learned =
        [
            .. undecided
                .Select(kind => Shown(adopted.Model, [.. candidates[kind]]))
                .OfType<ThemeAnswer>()
                .Select(answer => answer.Place with { Chance = answer.Chance }),
        ];
        ILookup<SegmentKind, ThemePlace> themes = ruled.Themes.Concat(learned).ToLookup(place => place.Kind);

        return themes[SegmentKind.Ending].Any(ending => themes[SegmentKind.Opening].Any(opening => ending.Starts < opening.Ends)) ? [] : learned;
    }

    public static ThemeAnswer? Shown(ThemeModel model, IReadOnlyList<ThemeCandidate> candidates)
    {
        ArgumentNullException.ThrowIfNull(model);

        return model.Answer(candidates) is { Chance: >= LeastChance } answer ? answer with { Chance = Math.Min(answer.Chance, MostChance) } : null;
    }
}
