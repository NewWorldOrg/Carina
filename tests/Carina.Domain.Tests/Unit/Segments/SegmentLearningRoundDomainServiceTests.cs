using Carina.Domain.Segments;
using Carina.TestSupport;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class SegmentLearningRoundDomainServiceTests
{
    private static readonly CancellationToken Cancel = CancellationToken.None;

    private static readonly DateTime Now = new(2026, 11, 12, 12, 0, 0, DateTimeKind.Utc);

    private static readonly DateOnly Today = SegmentLearningRound.DayOf(Now);

    private readonly HeldSegmentLearningRounds rounds = new();

    private readonly HeldSegmentModelVersions versions = new();

    private readonly HeldLearningMaterialChanges changes = new();

    private readonly HandTurnedClock clock = new(Now.AddMinutes(40));

    private SegmentLearningRoundDomainService Service => new(rounds, versions, changes, new UnguardedWrites(), clock);

    [Fact(DisplayName = "BR-CD-004: the day's round is due until a round of that day is kept, failed included, and the next day's is due again")]
    public async Task TheDaysRoundIsDueOnce()
    {
        Assert.True(await Service.IsDueAsync(Today, Cancel));

        await Service.EndAsync(Today, Now, LearningResult.Failed, Cancel);

        Assert.False(await Service.IsDueAsync(Today, Cancel));
        Assert.True(await Service.IsDueAsync(Today.AddDays(1), Cancel));
    }

    [Fact(DisplayName = "BR-CD-004: a round has something new to learn from until one has read the recordings, and later only when what learning reads changed after the last one that did, a round that failed or found nothing new counting for neither")]
    public async Task ARoundHasNewsOnlyAfterAChange()
    {
        await Service.EndAsync(Today.AddDays(-2), Now.AddDays(-2), LearningResult.Failed, Cancel);

        Assert.True(await Service.HasNewsAsync(Cancel));

        await Service.EndAsync(Today.AddDays(-1), Now.AddDays(-1), LearningResult.Of([], SeriesLinks.None, null), Cancel);
        await Service.EndAsync(Today, Now, LearningResult.NothingNew, Cancel);
        changes.LastChanged = Now.AddDays(-1);

        Assert.False(await Service.HasNewsAsync(Cancel));

        changes.LastChanged = Now.AddDays(-1).AddSeconds(1);

        Assert.True(await Service.HasNewsAsync(Cancel));
    }

    [Fact(DisplayName = "BR-CD-029: a round that adopted what it learned puts it in use as the next version, made when the round ended, and is kept naming it with the figures")]
    public async Task AnAdoptedModelIsTheNextVersion()
    {
        LearningResult learned = LearningResult.Of([.. ThemeTrialTests.Weeks("架空の物語", 4), .. ThemeTrialTests.Weeks("べつの航海", 4), .. ThemeTrialTests.Weeks("さらに別の庭", 4)], SeriesLinks.None, null);

        SegmentLearningRound round = await Service.EndAsync(Today, Now, learned, Cancel);

        Assert.Equal((2, Now.AddMinutes(40), learned.Model), (versions.InUse.Number, versions.InUse.MadeAt, versions.InUse.Model));
        Assert.Equal((Today, Now, SegmentTrainingOutcome.Adopted, (int?)2, learned.Figures), (round.Day, round.TakenAt, round.Outcome, round.Version, round.Figures));
        Assert.Same(round, Assert.Single(rounds.Taken));
    }

    [Fact(DisplayName = "BR-CD-029: a round that found the model in use no longer good enough puts a version without a model in use")]
    public async Task GoingBackIsAVersionWithoutAModel()
    {
        versions.Keep(2, HandMadeModels.ForBothThemes);

        SegmentLearningRound round = await Service.EndAsync(Today, Now, LearningResult.Of([], SeriesLinks.None, versions.InUse.Model), Cancel);

        Assert.Equal((3, (AdoptedModel?)null), (versions.InUse.Number, versions.InUse.Model));
        Assert.Equal((SegmentTrainingOutcome.WentBack, (int?)3, LearningFigures.None), (round.Outcome, round.Version, round.Figures));
    }

    [Fact(DisplayName = "BR-CD-004: a day keeps one round, and a second is refused")]
    public async Task ADayKeepsOneRound()
    {
        SegmentLearningRound first = await Service.EndAsync(Today, Now, LearningResult.NothingNew, Cancel);

        await Assert.ThrowsAsync<InvalidOperationException>(() => Service.EndAsync(Today, Now.AddMinutes(10), LearningResult.Failed, Cancel));

        Assert.Same(first, Assert.Single(rounds.Taken));
    }

    [Fact(DisplayName = "BR-CD-004, BR-CD-029: a round that changes nothing makes no version, and one that stopped partway is refused with no version made")]
    public async Task ARoundThatChangesNothingMakesNoVersion()
    {
        LearningResult notYet = LearningResult.Of(ThemeTrialTests.Weeks("架空の物語", 4), SeriesLinks.None, null);

        await Service.EndAsync(Today, Now, notYet, Cancel);
        await Service.EndAsync(Today.AddDays(1), Now.AddDays(1), LearningResult.NothingNew, Cancel);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => Service.EndAsync(Today.AddDays(2), Now.AddDays(2), LearningResult.Stopped, Cancel));

        Assert.Equal([SegmentTrainingOutcome.NotYet, SegmentTrainingOutcome.NothingNew], rounds.Taken.Select(round => round.Outcome));
        Assert.Single(versions.Kept);
    }
}
