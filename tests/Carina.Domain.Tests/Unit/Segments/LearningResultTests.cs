using Carina.Domain.Segments;
using Carina.TestSupport;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class LearningResultTests
{
    private const SegmentKind Opening = SegmentKind.Opening;

    private const SegmentKind Ending = SegmentKind.Ending;

    private static readonly ThemeQuestion[] Few = ThemeTrialTests.Weeks("架空の物語", 4);

    private static readonly ThemeQuestion[] Enough = [.. Few, .. ThemeTrialTests.Weeks("べつの航海", 4), .. ThemeTrialTests.Weeks("さらに別の庭", 4)];

    [Fact(DisplayName = "BR-CD-029: with no example there is nothing to learn from, and a model in use is let go")]
    public void WithoutAnExampleAModelInUseIsLetGo()
    {
        Assert.Equal((SegmentTrainingOutcome.NothingToLearnFrom, false, null, null), Told(LearningResult.Of([], SeriesLinks.None, null)));
        Assert.Equal((SegmentTrainingOutcome.WentBack, true, LearningFigures.None, null), Told(LearningResult.Of([], SeriesLinks.None, HandMadeModels.ForBothThemes)));
    }

    [Fact(DisplayName = "BR-CD-029: with too few right answers what was learned is not used yet, and a model in use is let go, the figures told either way")]
    public void WithTooFewRightAnswersNothingIsUsed()
    {
        LearningFigures figures = ThemeTrial.Of(Few, SeriesLinks.None)!.Figures;

        Assert.Equal((SegmentTrainingOutcome.NotYet, false, figures, null), Told(LearningResult.Of(Few, SeriesLinks.None, null)));
        Assert.Equal((SegmentTrainingOutcome.WentBack, true, figures, null), Told(LearningResult.Of(Few, SeriesLinks.None, HandMadeModels.ForBothThemes)));
    }

    [Fact(DisplayName = "BR-CD-029: with enough right answers for the opening alone, the model learned from every series is adopted for the opening")]
    public void WhatIsGoodEnoughIsAdoptedForItsKind()
    {
        ThemeTrial trial = ThemeTrial.Of(Enough, SeriesLinks.None)!;
        LearningResult result = LearningResult.Of(Enough, SeriesLinks.None, null);

        Assert.Equal((SegmentTrainingOutcome.Adopted, true, new LearningFigures(new ThemeFigures(12, 3, 1), null)), (result.Outcome, result.ChangesTheModel, result.Figures));
        Assert.Equal([Opening], result.Model!.Kinds);
        Assert.Equal(trial.Model.Weights, result.Model.Model.Weights);
    }

    [Fact(DisplayName = "BR-CD-029: a model that answers what is open as the one in use does changes nothing, and one that answers it otherwise, or for other kinds, takes its place")]
    public void AModelThatAnswersAlikeChangesNothing()
    {
        ThemeQuestion[] open = [.. Enough, Few[0] with { Decided = null, IsDecidedByOtherEpisodes = false }];
        AdoptedModel learned = LearningResult.Of(open, SeriesLinks.None, null).Model!;

        Assert.Equal(
            (SegmentTrainingOutcome.Unchanged, false, new LearningFigures(new ThemeFigures(12, 3, 1), null), null),
            Told(LearningResult.Of(open, SeriesLinks.None, new AdoptedModel(learned.Model, [Opening]))));
        Assert.Equal(SegmentTrainingOutcome.Adopted, LearningResult.Of(open, SeriesLinks.None, HandMadeModels.Answering(-2, Opening)).Outcome);
        Assert.Equal([Opening], LearningResult.Of(open, SeriesLinks.None, new AdoptedModel(learned.Model, [Opening, Ending])).Model?.Kinds);
    }

    [Fact(DisplayName = "BR-CD-004: a round that could not read every recording ends as failed when it would take a kind in use away, and as it is otherwise")]
    public void ARoundThatCouldNotReadEveryRecordingTakesNoKindAway()
    {
        LearningResult wentBack = LearningResult.Of(Few, SeriesLinks.None, HandMadeModels.ForBothThemes);
        LearningResult adopted = LearningResult.Of(Enough, SeriesLinks.None, null);
        LearningResult notYet = LearningResult.Of(Few, SeriesLinks.None, null);

        Assert.Same(LearningResult.Failed, wentBack.WithRecordingsLeftOut(HandMadeModels.ForBothThemes));
        Assert.Same(LearningResult.Failed, adopted.WithRecordingsLeftOut(HandMadeModels.ForBothThemes));
        Assert.Same(LearningResult.Failed, adopted.WithRecordingsLeftOut(HandMadeModels.Answering(2, Ending)));
        Assert.Same(adopted, adopted.WithRecordingsLeftOut(HandMadeModels.Answering(2, Opening)));
        Assert.Same(adopted, adopted.WithRecordingsLeftOut(null));
        Assert.Same(notYet, notYet.WithRecordingsLeftOut(null));
    }

    [Fact(DisplayName = "BR-CD-004: a round that learned nothing new leaves the kinds in use as they are, whether it read every recording or not")]
    public void ARoundThatChangesNothingTakesNoKindAway()
    {
        LearningResult unchanged = LearningResult.Of(Enough, SeriesLinks.None, LearningResult.Of(Enough, SeriesLinks.None, null).Model);

        Assert.Equal(SegmentTrainingOutcome.Unchanged, unchanged.Outcome);
        Assert.Same(unchanged, unchanged.WithRecordingsLeftOut(HandMadeModels.Answering(2, Opening)));
        Assert.Same(LearningResult.NothingNew, LearningResult.NothingNew.WithRecordingsLeftOut(HandMadeModels.ForBothThemes));
        Assert.Same(LearningResult.Stopped, LearningResult.Stopped.WithRecordingsLeftOut(HandMadeModels.ForBothThemes));
    }

    [Fact(DisplayName = "BR-CD-004: a round with nothing new, one that failed and one that stopped partway have neither figures nor a model")]
    public void ARoundThatLearnedNothingHasNoFigures()
    {
        Assert.Equal((SegmentTrainingOutcome.NothingNew, false, null, null), Told(LearningResult.NothingNew));
        Assert.Equal((SegmentTrainingOutcome.Failed, false, null, null), Told(LearningResult.Failed));
        Assert.Equal((SegmentTrainingOutcome.Stopped, false, null, null), Told(LearningResult.Stopped));
    }

    private static (SegmentTrainingOutcome Outcome, bool ChangesTheModel, LearningFigures? Figures, AdoptedModel? Model) Told(LearningResult result)
        => (result.Outcome, result.ChangesTheModel, result.Figures, result.Model);
}
