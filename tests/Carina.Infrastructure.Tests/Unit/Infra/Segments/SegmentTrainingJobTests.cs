using Carina.Domain.Segments;
using Carina.Infrastructure.Segments;
using Carina.TestSupport;

using Microsoft.Extensions.Logging;

namespace Carina.Infrastructure.Tests.Unit.Infra.Segments;

[Trait("Category", "Unit")]
public sealed class SegmentTrainingJobTests : IDisposable
{
    private static readonly CancellationToken Cancel = CancellationToken.None;

    private static readonly DateOnly Day = new(2026, 11, 2);

    private static readonly LearningFigures Enough = new(new ThemeFigures(12, 3, 1), new ThemeFigures(6, 2, 0.75));

    private static readonly LearningFigures TooLittle = new(new ThemeFigures(8, 2, 1), new ThemeFigures(3, 1, 0.75));

    private readonly SegmentTrainingHarness harness = new();

    public void Dispose() => harness.Dispose();

    [Fact(DisplayName = "BR-CD-004, BR-CS-003: a round that adopts what it learned adds one version with the model, in use from then on, and is kept with that version's number and its figures")]
    public async Task ARoundThatAdoptsAddsOneVersionWithItsModel()
    {
        harness.Trainer.Questions = SegmentTrainingHarness.TeachingEnough;

        SegmentTrainingLook look = await harness.Job().LookAsync(Cancel);

        Assert.Equal(SpareTimeVerdict.Spare, look.Verdict);
        Assert.Same(look.Round, Assert.Single(harness.Rounds.Taken));
        Assert.Equal(new KeptRound(Day, SegmentTrainingOutcome.Adopted, 2, Enough), KeptRound.Of(look.Round!));
        Assert.Equal([1, 2], harness.Versions.Kept.Select(version => version.Number));
        Assert.Equal((2, harness.Now), (harness.Versions.InUse.Number, harness.Versions.InUse.MadeAt));
        Assert.Equal([SegmentKind.Opening], harness.Versions.InUse.Model?.Kinds);
    }

    [Theory(DisplayName = "BR-CD-004, BR-CS-003: a round that finds the model in use right too seldom, or nothing to learn from any more, adds one version without a model, in use from then on, and is kept with that version's number and its figures")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ARoundThatGoesBackAddsOneVersionWithoutAModel(bool teaches)
    {
        harness.Versions.Keep(2, HandMadeModels.ForBothThemes);
        harness.Trainer.Questions = teaches ? SegmentTrainingHarness.TeachingTooLittle : [];

        await harness.Job().LookAsync(Cancel);

        Assert.Equal([new KeptRound(Day, SegmentTrainingOutcome.WentBack, 3, teaches ? TooLittle : LearningFigures.None)], harness.Rounds.Taken.Select(KeptRound.Of));
        Assert.Equal([1, 2, 3], harness.Versions.Kept.Select(version => version.Number));
        Assert.Equal((3, (AdoptedModel?)null), (harness.Versions.InUse.Number, harness.Versions.InUse.Model));
    }

    [Theory(DisplayName = "BR-CD-004, BR-CS-003: a round with nothing new, nothing to learn from, answers not right often enough yet or answers like those of the model in use adds no version, and is kept with its figures when it has any")]
    [InlineData(SegmentTrainingOutcome.NothingNew)]
    [InlineData(SegmentTrainingOutcome.NothingToLearnFrom)]
    [InlineData(SegmentTrainingOutcome.NotYet)]
    [InlineData(SegmentTrainingOutcome.Unchanged)]
    public async Task ARoundThatEndsAnyOtherWayAddsNoVersion(SegmentTrainingOutcome outcome)
    {
        LearningFigures? figures = outcome switch
        {
            SegmentTrainingOutcome.NotYet => TooLittle,
            SegmentTrainingOutcome.Unchanged => Enough,
            _ => null,
        };
        await LayOutARoundEndingAsync(outcome);
        IReadOnlyList<SegmentModelVersion> before = harness.Versions.Kept;

        SegmentTrainingLook look = await harness.Job().LookAsync(Cancel);

        Assert.Equal(new KeptRound(Day, outcome, null, figures), KeptRound.Of(look.Round!));
        Assert.Same(look.Round, harness.Rounds.Taken[^1]);
        Assert.Equal(before, harness.Versions.Kept);
    }

    [Fact(DisplayName = "BR-CD-004, BR-CS-003: the trainer is given the model of the version in use, the one with the highest number, and none when that version has none")]
    public async Task TheTrainerIsGivenTheModelOfTheVersionInUse()
    {
        AdoptedModel inUse = HandMadeModels.Answering(1, SegmentKind.Ending);
        harness.Versions.Keep(2, HandMadeModels.ForBothThemes);
        harness.Versions.Keep(3, inUse);

        await harness.Job().LookAsync(Cancel);
        harness.Clock.Turn(TimeSpan.FromDays(1));
        harness.Changes.LastChanged = harness.Now;
        await harness.Job().LookAsync(Cancel);

        Assert.Equal([inUse, null], harness.Trainer.Asked);
        Assert.Equal([SegmentTrainingOutcome.WentBack, SegmentTrainingOutcome.NothingToLearnFrom], harness.Rounds.Taken.Select(round => round.Outcome));
    }

    [Fact(DisplayName = "BR-CD-004: while anything is recorded nothing is learned and the day's round waits for spare time")]
    public async Task NothingHappensWhileTheMachineIsBusy()
    {
        harness.Recording = true;
        harness.Trainer.Questions = SegmentTrainingHarness.TeachingEnough;
        SegmentTrainingJob job = harness.Job();

        SegmentTrainingLook busy = await job.LookAsync(Cancel);
        int askedMeanwhile = harness.Trainer.Asked.Count;
        harness.Recording = false;
        SegmentTrainingLook spare = await job.LookAsync(Cancel);

        Assert.Equal(new SegmentTrainingLook(SpareTimeVerdict.Recording, null), busy);
        Assert.Equal(0, askedMeanwhile);
        Assert.Equal(SegmentTrainingOutcome.Adopted, spare.Round?.Outcome);
        Assert.Single(harness.Trainer.Asked);
    }

    [Fact(DisplayName = "BR-CD-004: a recording starting while a round learns stops it, no version added and no day taken, one log line says so, and the round is taken again in spare time the same day")]
    public async Task ARoundStoppedByARecordingIsTakenAgainTheSameDay()
    {
        harness.Trainer.Questions = SegmentTrainingHarness.TeachingEnough;
        harness.Trainer.WhileLearning = () =>
        {
            harness.Recording = true;

            return Task.CompletedTask;
        };

        SegmentTrainingLook stopped = await harness.Job().LookAsync(Cancel);
        SegmentTrainingLook busy = await harness.Job().LookAsync(Cancel);
        (int rounds, int versions) = (harness.Rounds.Taken.Count, harness.Versions.Kept.Count);
        (LogLevel level, string line, _) = Assert.Single(harness.Log.Lines);
        harness.Trainer.WhileLearning = null;
        harness.Recording = false;
        harness.Clock.Turn(TimeSpan.FromHours(2));
        SegmentTrainingLook resumed = await harness.Job().LookAsync(Cancel);

        Assert.Equal(new SegmentTrainingLook(SpareTimeVerdict.Spare, null), stopped);
        Assert.Equal(new SegmentTrainingLook(SpareTimeVerdict.Recording, null), busy);
        Assert.Equal((0, 1), (rounds, versions));
        Assert.Equal(LogLevel.Information, level);
        Assert.StartsWith("The round of learning of 2026-11-02 stopped partway", line, StringComparison.Ordinal);
        Assert.Equal(new KeptRound(Day, SegmentTrainingOutcome.Adopted, 2, Enough), KeptRound.Of(resumed.Round!));
        Assert.Same(resumed.Round, Assert.Single(harness.Rounds.Taken));
    }

    [Fact(DisplayName = "BR-CD-004: while another process takes a round, nothing is learned and no day is taken")]
    public async Task NothingIsLearnedWhileAnotherProcessTakesARound()
    {
        harness.Rounds.HeldElsewhere = true;
        harness.Trainer.Questions = SegmentTrainingHarness.TeachingEnough;

        SegmentTrainingLook look = await harness.Job().LookAsync(Cancel);

        Assert.Equal(new SegmentTrainingLook(null, null), look);
        Assert.Empty(harness.Trainer.Asked);
        Assert.Empty(harness.Rounds.Taken);
    }

    [Fact(DisplayName = "BR-CD-004: a day another process took just before the turn was got is not taken again")]
    public async Task ADayTakenBeforeTheTurnWasGotIsNotTakenAgain()
    {
        SegmentLearningRound theirs = SegmentLearningRound.Rehydrate(Day, SegmentTrainingHarness.Start, SegmentTrainingOutcome.NothingNew);
        harness.Store.BeforeTheTurn = () => harness.Rounds.TakeAsync(theirs, Cancel);
        harness.Trainer.Questions = SegmentTrainingHarness.TeachingEnough;

        SegmentTrainingLook look = await harness.Job().LookAsync(Cancel);

        Assert.Equal(new SegmentTrainingLook(null, null), look);
        Assert.Equal(1, harness.Rounds.Holds);
        Assert.Empty(harness.Trainer.Asked);
        Assert.Same(theirs, Assert.Single(harness.Rounds.Taken));
    }

    [Theory(DisplayName = "BR-CD-004: a round holds its turn as long as it learns and gives it back once it ends, one that fails too")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARoundHoldsItsTurnWhileItLearns(bool fails)
    {
        IAsyncDisposable? meanwhile = null;
        harness.Trainer.Failure = fails ? new InvalidDataException("The learning data could not be read.") : null;
        harness.Trainer.WhileLearning = async () => meanwhile = await harness.Rounds.HoldAsync(Cancel);

        await Record.ExceptionAsync(() => harness.Job().LookAsync(Cancel));
        IAsyncDisposable? afterwards = await harness.Rounds.HoldAsync(Cancel);

        Assert.Single(harness.Trainer.Asked);
        Assert.Null(meanwhile);
        Assert.NotNull(afterwards);
    }

    [Fact(DisplayName = "BR-CD-004: the day's round is taken once, not again after the process starts again, and again once the next day begins at three in the morning in Japan")]
    public async Task TheRoundIsTakenOnceADay()
    {
        SegmentTrainingLook first = await harness.Job().LookAsync(Cancel);
        harness.Clock.Turn(TimeSpan.FromHours(23));
        harness.Changes.LastChanged = harness.Now;
        SegmentTrainingLook again = await harness.Job().LookAsync(Cancel);
        harness.Clock.Turn(TimeSpan.FromMinutes(30));
        SegmentTrainingLook nextDay = await harness.Job().LookAsync(Cancel);

        Assert.Equal(new SegmentTrainingLook(null, null), again);
        Assert.Equal([Day, Day.AddDays(1)], new[] { first, nextDay }.Select(look => look.Round?.Day));
        Assert.Equal((2, 2), (harness.Rounds.Holds, harness.Trainer.Asked.Count));
    }

    [Theory(DisplayName = "BR-CD-004: a round still learning when the next day begins is kept for the day it began on, with the time it began at, one that then fails too, and the next day's round is still taken")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARoundIsKeptForTheDayItBeganOn(bool fails)
    {
        harness.Clock.Turn(TimeSpan.FromHours(23));
        DateTime began = harness.Now;
        harness.Trainer.Failure = fails ? new InvalidDataException("The learning data could not be read.") : null;
        harness.Trainer.WhileLearning = () =>
        {
            harness.Clock.Turn(TimeSpan.FromHours(1));

            return Task.CompletedTask;
        };

        await Record.ExceptionAsync(() => harness.Job().LookAsync(Cancel));
        harness.Trainer.WhileLearning = null;
        harness.Trainer.Failure = null;
        await harness.Job().LookAsync(Cancel);

        Assert.Equal([(Day, began), (Day.AddDays(1), began.AddHours(1))], harness.Rounds.Taken.Select(round => (round.Day, round.TakenAt)));
        Assert.Equal(fails ? SegmentTrainingOutcome.Failed : SegmentTrainingOutcome.NothingToLearnFrom, harness.Rounds.Taken[0].Outcome);
    }

    [Theory(DisplayName = "BR-CD-004: with nothing learning reads changed since the last round that read the recordings, however that round ended, the next day's round ends with nothing new and the trainer is not asked")]
    [InlineData(SegmentTrainingOutcome.NothingToLearnFrom)]
    [InlineData(SegmentTrainingOutcome.NotYet)]
    [InlineData(SegmentTrainingOutcome.Adopted)]
    [InlineData(SegmentTrainingOutcome.Unchanged)]
    [InlineData(SegmentTrainingOutcome.WentBack)]
    public async Task NothingChangedLearnsNothing(SegmentTrainingOutcome read)
    {
        await LayOutARoundEndingAsync(read);
        harness.Changes.LastChanged = SegmentTrainingHarness.Start;
        await harness.Job().LookAsync(Cancel);
        harness.Clock.Turn(TimeSpan.FromDays(1));

        await harness.Job().LookAsync(Cancel);

        Assert.Equal([(Day, read), (Day.AddDays(1), SegmentTrainingOutcome.NothingNew)], harness.Rounds.Taken.Select(round => (round.Day, round.Outcome)));
        Assert.Single(harness.Trainer.Asked);
    }

    [Theory(DisplayName = "BR-CD-004: a round with nothing new, or one that failed, does not count as having read the recordings, so what changed before it is learned from the day after")]
    [InlineData(SegmentTrainingOutcome.NothingNew)]
    [InlineData(SegmentTrainingOutcome.Failed)]
    public async Task ARoundThatReadNoRecordingsIsNotCounted(SegmentTrainingOutcome unread)
    {
        await harness.Job().LookAsync(Cancel);
        harness.Clock.Turn(TimeSpan.FromDays(1));
        DateTime changed = harness.Now.AddHours(-1);
        harness.Changes.LastChanged = unread is SegmentTrainingOutcome.Failed ? changed : null;
        harness.Trainer.Failure = unread is SegmentTrainingOutcome.Failed ? new InvalidDataException("The learning data could not be read.") : null;
        await Record.ExceptionAsync(() => harness.Job().LookAsync(Cancel));
        harness.Changes.LastChanged = changed;
        harness.Trainer.Failure = null;
        harness.Clock.Turn(TimeSpan.FromDays(1));

        await harness.Job().LookAsync(Cancel);

        Assert.Equal(
            [SegmentTrainingOutcome.NothingToLearnFrom, unread, SegmentTrainingOutcome.NothingToLearnFrom],
            harness.Rounds.Taken.Select(round => round.Outcome));
    }

    [Fact(DisplayName = "BR-CD-004: something changed after the last round that read the recordings was taken, even while it was learning, is learned from the next day")]
    public async Task SomethingChangedSinceIsLearnedFrom()
    {
        harness.Trainer.WhileLearning = () =>
        {
            harness.Changes.LastChanged = harness.Now.AddSeconds(1);
            harness.Clock.Turn(TimeSpan.FromMinutes(40));

            return Task.CompletedTask;
        };
        await harness.Job().LookAsync(Cancel);
        harness.Trainer.WhileLearning = null;
        harness.Trainer.Questions = SegmentTrainingHarness.TeachingEnough;
        harness.Clock.Turn(TimeSpan.FromDays(1));

        SegmentTrainingLook look = await harness.Job().LookAsync(Cancel);

        Assert.Equal(SegmentTrainingOutcome.Adopted, look.Round?.Outcome);
        Assert.Equal(2, harness.Trainer.Asked.Count);
    }

    [Theory(DisplayName = "BR-CD-004: a round that fails, while it learns or before that, is kept as failed with no version added, throws what it failed with, and is not taken again that day")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AFailedRoundIsKeptAsFailedAndStillThrown(bool whileLearning)
    {
        InvalidDataException failure = new("The learning data could not be read.");
        harness.Trainer.Failure = whileLearning ? failure : null;
        harness.Store.Unreadable = whileLearning ? null : failure;

        InvalidDataException thrown = await Assert.ThrowsAsync<InvalidDataException>(() => harness.Job().LookAsync(Cancel));
        harness.Trainer.Failure = null;
        harness.Store.Unreadable = null;
        SegmentTrainingLook again = await harness.Job().LookAsync(Cancel);

        Assert.Same(failure, thrown);
        Assert.Equal([new KeptRound(Day, SegmentTrainingOutcome.Failed)], harness.Rounds.Taken.Select(KeptRound.Of));
        Assert.Single(harness.Versions.Kept);
        Assert.Equal(new SegmentTrainingLook(null, null), again);
        Assert.Empty(harness.Log.Lines);
    }

    [Fact(DisplayName = "BR-CD-004: a failed round that cannot be kept is an error carrying why it could not, throws what the round failed with, and is taken again at the next look")]
    public async Task AFailureThatCannotBeKeptIsLogged()
    {
        InvalidDataException failure = new("The learning data could not be read.");
        StoreRefusedException refusal = new("The round could not be kept.");
        harness.Trainer.Failure = failure;
        harness.Store.Refusal = refusal;

        InvalidDataException thrown = await Assert.ThrowsAsync<InvalidDataException>(() => harness.Job().LookAsync(Cancel));
        harness.Trainer.Failure = null;
        harness.Store.Refusal = null;
        (LogLevel level, string line, Exception? carried) = Assert.Single(harness.Log.Lines);
        await harness.Job().LookAsync(Cancel);

        Assert.Same(failure, thrown);
        Assert.Equal(LogLevel.Error, level);
        Assert.StartsWith("The failed round of learning of 2026-11-02 could not be kept as finished", line, StringComparison.Ordinal);
        Assert.Same(refusal, carried);
        Assert.Equal([new KeptRound(Day, SegmentTrainingOutcome.NothingToLearnFrom)], harness.Rounds.Taken.Select(KeptRound.Of));
    }

    [Fact(DisplayName = "BR-CD-004: a round interrupted by the process stopping is not kept as failed, and is taken again once the process is back")]
    public async Task ARoundInterruptedByTheProcessStoppingIsTakenAgain()
    {
        using CancellationTokenSource stopping = new();
        harness.Trainer.WhileLearning = () =>
        {
            stopping.Cancel();

            return Task.FromCanceled(stopping.Token);
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => harness.Job().LookAsync(stopping.Token));
        harness.Trainer.WhileLearning = null;
        await harness.Job().LookAsync(Cancel);

        Assert.Equal([new KeptRound(Day, SegmentTrainingOutcome.NothingToLearnFrom)], harness.Rounds.Taken.Select(KeptRound.Of));
    }

    [Fact(DisplayName = "BR-CD-004: a round that learned but could not be kept throws why it could not, is not said to have ended, and is taken again at the next look")]
    public async Task ARoundThatCouldNotBeKeptIsTakenAgain()
    {
        StoreRefusedException refusal = new("The round could not be kept.");
        harness.Trainer.Questions = SegmentTrainingHarness.TeachingTooLittle;
        harness.Store.Refusal = refusal;

        StoreRefusedException thrown = await Assert.ThrowsAsync<StoreRefusedException>(() => harness.Job().LookAsync(Cancel));
        int said = harness.Log.Lines.Count;
        harness.Store.Refusal = null;
        await harness.Job().LookAsync(Cancel);

        Assert.Same(refusal, thrown);
        Assert.Equal(0, said);
        Assert.Equal(2, harness.Trainer.Asked.Count);
        Assert.Equal([new KeptRound(Day, SegmentTrainingOutcome.NotYet, null, TooLittle)], harness.Rounds.Taken.Select(KeptRound.Of));
    }

    [Theory(DisplayName = "BR-CD-004: a finished round writes one log line with how it ended and its figures, without figures when it has none, and one more with the version it made")]
    [InlineData(
        SegmentTrainingOutcome.Adopted,
        "The round of learning of 2026-11-02 ended Adopted: 12 openings right in 3 series (100.0 %), 6 endings right in 2 series (75.0 %).",
        "Version 2 of the model is in use from now on, and the recordings are detected again with it in spare time.")]
    [InlineData(
        SegmentTrainingOutcome.WentBack,
        "The round of learning of 2026-11-02 ended WentBack: 8 openings right in 2 series (100.0 %), 3 endings right in 1 series (75.0 %).",
        "Version 3 of the model is in use from now on, and the recordings are detected again with it in spare time.")]
    [InlineData(SegmentTrainingOutcome.Unchanged, "The round of learning of 2026-11-02 ended Unchanged: 12 openings right in 3 series (100.0 %), 6 endings right in 2 series (75.0 %).")]
    [InlineData(SegmentTrainingOutcome.NotYet, "The round of learning of 2026-11-02 ended NotYet: 8 openings right in 2 series (100.0 %), 3 endings right in 1 series (75.0 %).")]
    [InlineData(SegmentTrainingOutcome.NothingToLearnFrom, "The round of learning of 2026-11-02 ended NothingToLearnFrom.")]
    [InlineData(SegmentTrainingOutcome.NothingNew, "The round of learning of 2026-11-02 ended NothingNew.")]
    public async Task AFinishedRoundWritesHowItEnded(SegmentTrainingOutcome outcome, params string[] lines)
    {
        await LayOutARoundEndingAsync(outcome);

        await harness.Job().LookAsync(Cancel);

        Assert.Equal(lines.Select(line => (LogLevel.Information, line)), harness.Log.Lines.Select(line => (line.Level, line.Line)));
    }

    [Fact(DisplayName = "BR-CD-004, BR-CD-029: a round that lets the model in use go because there is nothing to try writes so for the openings and for the endings")]
    public async Task ARoundWithNothingToTrySaysSo()
    {
        harness.Versions.Keep(2, HandMadeModels.ForBothThemes);
        harness.Trainer.Questions = [];

        await harness.Job().LookAsync(Cancel);

        Assert.Equal("The round of learning of 2026-11-02 ended WentBack: no openings to try, no endings to try.", harness.Log.Lines[0].Line);
    }

    [Fact(DisplayName = "a round that fails is said so and not taken again that day, and the job goes on to the next day's round")]
    public async Task AFailedRoundIsTakenAgainTheNextDay()
    {
        harness.Trainer.Failure = new InvalidDataException("The learning data could not be read.");
        SegmentTrainingJob job = harness.Job(new SegmentTrainingSettings { BeforeFirstLook = TimeSpan.FromMinutes(1), BetweenLooks = TimeSpan.FromHours(12) });
        await job.StartAsync(Cancel);

        await Eventually.Happens(() => harness.Clock.Pending > 0, "the job never waited for its first look");
        harness.Clock.Turn(TimeSpan.FromMinutes(1));
        await Eventually.Happens(() => harness.Log.Lines.Any(line => line.Level is LogLevel.Error), "the failed round was never said");
        harness.Trainer.Failure = null;
        harness.Trainer.Questions = SegmentTrainingHarness.TeachingEnough;
        await Eventually.Happens(() => harness.Clock.Pending > 0, "the job never waited for its next look");
        IReadOnlyList<TimeSpan> waiting = harness.Clock.Waiting;
        harness.Clock.Turn(TimeSpan.FromHours(12));
        await Eventually.Happens(() => harness.Clock.Pending > 0, "the job never waited after its second look");
        int askedOnTheDay = harness.Trainer.Asked.Count;
        harness.Clock.Turn(TimeSpan.FromHours(12));
        await Eventually.Happens(() => harness.Rounds.Taken.Count is 2, "the next day's round was never kept");
        await job.StopAsync(Cancel);

        Assert.Equal([TimeSpan.FromHours(12)], waiting);
        Assert.Equal(1, askedOnTheDay);
        Assert.IsType<InvalidDataException>(harness.Log.Lines.Single(line => line.Level is LogLevel.Error).Failure);
        Assert.Equal(
            [new KeptRound(Day, SegmentTrainingOutcome.Failed), new KeptRound(Day.AddDays(1), SegmentTrainingOutcome.Adopted, 2, Enough)],
            harness.Rounds.Taken.Select(KeptRound.Of));
    }

    private async Task LayOutARoundEndingAsync(SegmentTrainingOutcome outcome)
    {
        harness.Trainer.Questions = outcome switch
        {
            SegmentTrainingOutcome.Adopted or SegmentTrainingOutcome.Unchanged => SegmentTrainingHarness.TeachingEnough,
            SegmentTrainingOutcome.WentBack or SegmentTrainingOutcome.NotYet => SegmentTrainingHarness.TeachingTooLittle,
            _ => [],
        };

        if (outcome is SegmentTrainingOutcome.Unchanged or SegmentTrainingOutcome.WentBack)
        {
            harness.Versions.Keep(2, SegmentTrainingHarness.Learned);
        }

        if (outcome is SegmentTrainingOutcome.NothingNew)
        {
            await harness.Rounds.TakeAsync(SegmentLearningRound.Rehydrate(Day.AddDays(-1), SegmentTrainingHarness.Start.AddDays(-1), SegmentTrainingOutcome.NothingToLearnFrom), Cancel);
        }
    }

    private sealed record KeptRound(DateOnly Day, SegmentTrainingOutcome Outcome, int? Version = null, LearningFigures? Figures = null)
    {
        public static KeptRound Of(SegmentLearningRound round) => new(round.Day, round.Outcome, round.Version, round.Figures);
    }
}
