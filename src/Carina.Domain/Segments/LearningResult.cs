namespace Carina.Domain.Segments;

public sealed record LearningResult
{
    private LearningResult(SegmentTrainingOutcome outcome, LearningFigures? figures, AdoptedModel? model)
    {
        Outcome = outcome;
        Figures = figures;
        Model = model;
    }

    public static LearningResult NothingNew { get; } = new(SegmentTrainingOutcome.NothingNew, null, null);

    public static LearningResult Stopped { get; } = new(SegmentTrainingOutcome.Stopped, null, null);

    public static LearningResult Failed { get; } = new(SegmentTrainingOutcome.Failed, null, null);

    public SegmentTrainingOutcome Outcome { get; }

    public LearningFigures? Figures { get; }

    public AdoptedModel? Model { get; }

    public bool ChangesTheModel => Outcome is SegmentTrainingOutcome.Adopted or SegmentTrainingOutcome.WentBack;

    public static LearningResult Of(IReadOnlyList<ThemeQuestion> questions, SeriesLinks links, AdoptedModel? inUse)
    {
        if (ThemeTrial.Of(questions, links) is not { } trial)
        {
            return inUse is null ? new LearningResult(SegmentTrainingOutcome.NothingToLearnFrom, null, null) : WentBack(LearningFigures.None);
        }

        if (trial.Figures.Enough is not { Count: > 0 } kinds)
        {
            return inUse is null ? new LearningResult(SegmentTrainingOutcome.NotYet, trial.Figures, null) : WentBack(trial.Figures);
        }

        AdoptedModel learned = new(trial.Model, kinds);

        return inUse is not null && learned.AnswersLike(inUse, questions)
            ? new LearningResult(SegmentTrainingOutcome.Unchanged, trial.Figures, null)
            : new LearningResult(SegmentTrainingOutcome.Adopted, trial.Figures, learned);
    }

    public LearningResult WithRecordingsLeftOut(AdoptedModel? inUse)
        => ChangesTheModel && inUse is not null && !inUse.Kinds.All(kind => Model?.Kinds.Contains(kind) is true) ? Failed : this;

    private static LearningResult WentBack(LearningFigures figures) => new(SegmentTrainingOutcome.WentBack, figures, null);
}
