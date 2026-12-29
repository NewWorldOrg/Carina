namespace Carina.Domain.Segments;

public sealed record AdoptedModel
{
    public const double ChancesApart = 0.05;

    public AdoptedModel(ThemeModel model, IReadOnlyList<SegmentKind> kinds)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(kinds);

        if (kinds.Count is 0 || kinds.Distinct().Count() != kinds.Count || kinds.Any(kind => !LearnedThemes.Kinds.Contains(kind)))
        {
            throw new ArgumentException("A model is adopted for the opening, the ending or both.", nameof(kinds));
        }

        Model = model;
        Kinds = [.. LearnedThemes.Kinds.Where(kinds.Contains)];
    }

    public ThemeModel Model { get; }

    public IReadOnlyList<SegmentKind> Kinds { get; }

    public bool AnswersLike(AdoptedModel other, IReadOnlyList<ThemeQuestion> questions)
    {
        ArgumentNullException.ThrowIfNull(other);
        ArgumentNullException.ThrowIfNull(questions);

        return Kinds.SequenceEqual(other.Kinds)
               && questions
                   .Where(question => question.Decided is null && !question.IsDecidedByCaptions && Kinds.Contains(question.Kind))
                   .All(question => AreAlike(LearnedThemes.Shown(Model, question.Candidates), LearnedThemes.Shown(other.Model, question.Candidates)));
    }

    private static bool AreAlike(ThemeAnswer? one, ThemeAnswer? other)
        => one is null || other is null
            ? one is null && other is null
            : one.Place.IsShownAs(other.Place) && Math.Abs(one.Chance - other.Chance) < ChancesApart;
}
