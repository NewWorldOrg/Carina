using Carina.Domain.Recordings;
using Carina.Domain.Segments;
using Carina.Infrastructure.Segments;
using Carina.TestSupport;

using Microsoft.Extensions.Logging;

using static Carina.Infrastructure.Tests.Unit.Infra.Segments.SegmentDetectionHarness;

namespace Carina.Infrastructure.Tests.Unit.Infra.Segments;

[Trait("Category", "Unit")]
public sealed class SegmentTrainerTests : IDisposable
{
    private const int Weeks = 4;

    private static readonly CancellationToken Cancel = CancellationToken.None;

    private readonly SegmentDetectionHarness harness = new();

    private readonly ListedSkips skips = new();

    private readonly ListedSeeks seeks = new();

    private readonly KeptLines<SegmentTrainer> log = new();

    public void Dispose() => harness.Dispose();

    [Fact(DisplayName = "BR-CD-004: a round reads the recordings chosen to learn from, the latest ones of each series, each once and no other, and only the pictures of the episodes compared with them")]
    public async Task OnlyTheChosenRecordingsAreRead()
    {
        RecordingId another = await harness.ReadAsync(30, "べつの航海", anime: true);
        List<RecordingId> daily = [];

        for (int daysAgo = LearningSelection.MostOfASeries + 2; daysAgo > 0; daysAgo--)
        {
            daily.Add(await harness.ReadAsync(daysAgo, "架空の物語", anime: true));
        }

        await Trainer().TrainAsync(null, GoOn, Cancel);

        Assert.Equal([another, .. daily.Skip(2)], harness.Worklist.Read);
        Assert.Equal(daily.ToHashSet(), harness.Worklist.ComparedWith.ToHashSet());
    }

    [Theory(DisplayName = "BR-CD-006, BR-CD-027: the place a viewer skipped or sought past in a recording is learned from in that recording and in no other the round reads")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhatAViewerPassedIsLearnedFromInItsOwnRecording(bool skipped)
    {
        RecordingId early = await harness.ReadAsync(2, "架空の物語", cuts: [40, 110], anime: true);
        RecordingId late = await harness.ReadAsync(1, "べつの航海", cuts: AnOpening, anime: true);
        await PassedAsync(early, 60, 130, skipped);
        await PassedAsync(late, 40, 110, skipped);

        LearningResult eachTheOthers = await Trainer().TrainAsync(null, GoOn, Cancel);
        await PassedAsync(late, 60, 130, skipped);
        LearningResult itsOwn = await Trainer().TrainAsync(null, GoOn, Cancel);

        Assert.Equal((SegmentTrainingOutcome.NothingToLearnFrom, SegmentTrainingOutcome.NotYet), (eachTheOthers.Outcome, itsOwn.Outcome));
    }

    [Fact(DisplayName = "BR-CD-004: only the skip events and the seeks of the recordings a round reads are read")]
    public async Task OnlyTheRoundsSkipsAndSeeksAreRead()
    {
        RecordingId read = await harness.ReadAsync(2, "架空の物語", cuts: AnOpening, anime: true);
        RecordingId unread = await harness.ReadAsync(1, "架空のクイズ", cuts: AnOpening);
        await PassedAsync(unread, 60, 130, skipped: true);
        await PassedAsync(unread, 60, 130, skipped: false);

        LearningResult result = await Trainer().TrainAsync(null, GoOn, Cancel);

        Assert.Equal([read], skips.Listed.SelectMany(asked => asked));
        Assert.Equal([read], seeks.Listed.SelectMany(asked => asked));
        Assert.Equal(SegmentTrainingOutcome.NothingToLearnFrom, result.Outcome);
    }

    [Theory(DisplayName = "BR-CD-004: learning told to stop after a recording is read, the last one too, stops there, reads no further recording and learns nothing")]
    [InlineData(2)]
    [InlineData(3)]
    public async Task LearningStopsAtARecordingBoundary(int stopAt)
    {
        RecordingId first = await harness.ReadAsync(3, "架空の物語", cuts: AnOpening, anime: true);
        RecordingId second = await harness.ReadAsync(2, "架空の物語", cuts: AnOpening, anime: true);
        RecordingId third = await harness.ReadAsync(1, "架空の物語", cuts: AnOpening, anime: true);
        RecordingId[] recordings = [first, second, third];

        foreach (RecordingId recording in recordings)
        {
            await PassedAsync(recording, 60, 130, skipped: true);
        }

        Counted goOn = new(stopAt);

        LearningResult result = await Trainer().TrainAsync(null, goOn.AskedAsync, Cancel);

        Assert.Same(LearningResult.Stopped, result);
        Assert.Equal(stopAt, goOn.Asked);
        Assert.Equal(recordings.Take(stopAt), harness.Worklist.Read);
    }

    [Fact(DisplayName = "BR-CD-004: a recording whose data cannot be read is left out of the round and said so, and the round goes on and learns from the rest")]
    public async Task ARecordingThatCannotBeReadIsLeftOut()
    {
        RecordingId unreadable = await harness.ReadAsync(60, "架空の旅", cuts: AnOpening, anime: true);
        harness.Worklist.Unreadable.Add(unreadable);
        harness.KnowTheOpening(61, 129, await WeeklyAsync("架空の物語", station: 1));
        harness.KnowTheOpening(61, 129, await WeeklyAsync("べつの航海", station: 2));
        harness.KnowTheOpening(61, 129, await WeeklyAsync("さらに別の庭", station: 3));
        Counted goOn = new(stopAt: int.MaxValue);

        LearningResult result = await Trainer().TrainAsync(null, goOn.AskedAsync, Cancel);

        Assert.Equal(SegmentTrainingOutcome.Adopted, result.Outcome);
        Assert.Equal(1 + (3 * Weeks), goOn.Asked);
        (LogLevel level, string line, Exception? failure) = Assert.Single(log.Lines);
        Assert.Equal(LogLevel.Error, level);
        Assert.Contains(unreadable.Wire, line, StringComparison.Ordinal);
        Assert.IsType<InvalidDataException>(failure);
    }

    [Theory(DisplayName = "BR-CD-004: with a model in use, a round in which too few recordings are left because some could not be read ends as failed and says why, and the same recordings read whole let the model go")]
    [InlineData(true, SegmentTrainingOutcome.Failed)]
    [InlineData(false, SegmentTrainingOutcome.WentBack)]
    public async Task AModelInUseIsNotLetGoForRecordingsThatCannotBeRead(bool unreadable, SegmentTrainingOutcome outcome)
    {
        harness.KnowTheOpening(61, 129, await WeeklyAsync("架空の物語", station: 1));
        harness.KnowTheOpening(61, 129, await WeeklyAsync("べつの航海", station: 2));
        RecordingId[] third = await WeeklyAsync("さらに別の庭", station: 3);

        if (unreadable)
        {
            harness.KnowTheOpening(61, 129, third);
            harness.Worklist.Unreadable.UnionWith(third);
        }

        LearningResult result = await Trainer().TrainAsync(HandMadeModels.Answering(2, SegmentKind.Opening), GoOn, Cancel);

        Assert.Equal((outcome, null), (result.Outcome, result.Model));
        Assert.Equal(unreadable ? Weeks : 0, log.Lines.Count(line => line.Level is LogLevel.Error));
        Assert.Equal(unreadable ? 1 : 0, log.Lines.Count(line => line.Level is LogLevel.Warning && line.Line.Contains($"{Weeks} recording(s)", StringComparison.Ordinal)));
    }

    [Fact(DisplayName = "BR-CD-004, BR-CD-029: recordings whose openings are known by their songs teach a model, handed back with its figures once it is right in enough of them, and learning them again with that model in use changes nothing")]
    public async Task RecordingsThatTeachEnoughGiveAModel()
    {
        harness.KnowTheOpening(61, 129, await WeeklyAsync("架空の物語", station: 1));
        harness.KnowTheOpening(61, 129, await WeeklyAsync("べつの航海", station: 2));
        harness.KnowTheOpening(61, 129, await WeeklyAsync("さらに別の庭", station: 3));

        LearningResult learned = await Trainer().TrainAsync(null, GoOn, Cancel);
        LearningResult again = await Trainer().TrainAsync(learned.Model, GoOn, Cancel);

        Assert.Equal((SegmentTrainingOutcome.Adopted, new LearningFigures(new ThemeFigures(3 * Weeks, 3, 1), null)), (learned.Outcome, learned.Figures));
        Assert.Equal([SegmentKind.Opening], learned.Model?.Kinds);
        Assert.Equal((SegmentTrainingOutcome.Unchanged, (AdoptedModel?)null), (again.Outcome, again.Model));
        Assert.Empty(log.Lines);
    }

    [Fact(DisplayName = "BR-CD-029: two series the catalog heard one song in count as one when it is judged whether the answers are right in enough series")]
    public async Task SeriesHeardWithOneSongCountAsOne()
    {
        harness.KnowTheOpening(61, 129, [.. await WeeklyAsync("架空の物語", station: 1), .. await WeeklyAsync("べつの航海", station: 2)]);
        harness.KnowTheOpening(61, 129, await WeeklyAsync("さらに別の庭", station: 3));

        LearningResult result = await Trainer().TrainAsync(null, GoOn, Cancel);

        Assert.Equal((SegmentTrainingOutcome.NotYet, 2), (result.Outcome, result.Figures?.Opening?.Series));
    }

    [Theory(DisplayName = "BR-CD-004, BR-CD-029: recordings that teach nothing, or none at all, give nothing to learn from, and with a model in use the round goes back to the rules alone")]
    [InlineData(false, SegmentTrainingOutcome.NothingToLearnFrom)]
    [InlineData(true, SegmentTrainingOutcome.WentBack)]
    public async Task RecordingsThatTeachNothingGiveNoModel(bool hasModel, SegmentTrainingOutcome outcome)
    {
        AdoptedModel? inUse = hasModel ? HandMadeModels.ForBothThemes : null;

        LearningResult fromNone = await Trainer().TrainAsync(inUse, GoOn, Cancel);
        await harness.ReadAsync(1, "架空の物語", cuts: AnOpening, anime: true);
        LearningResult fromOne = await Trainer().TrainAsync(inUse, GoOn, Cancel);

        Assert.Equal([outcome, outcome], new[] { fromNone, fromOne }.Select(result => result.Outcome));
        Assert.All([fromNone, fromOne], result => Assert.Null(result.Model));
    }

    [Fact(DisplayName = "a stop asked for by the process stopping interrupts learning between recordings, and no recording is said to be unreadable for it")]
    public async Task TheProcessStoppingInterruptsLearning()
    {
        await harness.ReadAsync(2, "架空の物語", cuts: AnOpening, anime: true);
        await harness.ReadAsync(1, "架空の物語", cuts: AnOpening, anime: true);
        using CancellationTokenSource stopping = new();
        Counted goOn = new(stopAt: int.MaxValue, whenAsked: 1, then: stopping.Cancel);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Trainer().TrainAsync(null, goOn.AskedAsync, stopping.Token));
        Assert.Equal(1, goOn.Asked);
        Assert.Empty(log.Lines);
    }

    [Fact(DisplayName = "BR-CD-004: the counting of a round runs on the lowest priority scheduler, each recording's readings and questions and the learning itself pieces of work of their own")]
    public async Task TheCountingRunsOnTheLowestPriorityScheduler()
    {
        await harness.ReadAsync(2, "架空の物語", cuts: AnOpening, anime: true);
        await harness.ReadAsync(1, "架空の物語", cuts: AnOpening, anime: true);
        long before = harness.Lowest.Ran;

        await Trainer().TrainAsync(null, GoOn, Cancel);

        Assert.Equal(before + (2 * 2) + 1, harness.Lowest.Ran);
    }

    private static Task<bool> GoOn(CancellationToken cancellationToken) => Task.FromResult(true);

    private SegmentTrainer Trainer()
        => new(
            harness.Detecting(),
            new HeldTrainingWorklist(harness.Records),
            harness.Worklist,
            harness.Catalog,
            skips,
            seeks,
            harness.Lowest,
            log);

    private async Task<RecordingId[]> WeeklyAsync(string series, int station)
    {
        List<RecordingId> recordings = [];

        for (int week = 1; week <= Weeks; week++)
        {
            recordings.Add(await harness.ReadAsync(7 * week, series, station, AnOpening, anime: true));
        }

        return [.. recordings];
    }

    private async Task PassedAsync(RecordingId recording, double from, double to, bool skipped)
    {
        if (skipped)
        {
            await skips.TakeAsync(SkipEvent.Of(recording, new ViewerAction(Now, ViewerActionKind.Skipped, SegmentKind.Opening, TimeSpan.FromSeconds(from), TimeSpan.FromSeconds(to), 1)), Cancel);

            return;
        }

        await seeks.TakeAsync(SeekEvent.Of(recording, new ViewerSeek(Now, SeekAction.Forward, SeekMeans.Bar, TimeSpan.FromSeconds(from), TimeSpan.FromSeconds(to))), Cancel);
    }
}

internal sealed class HeldTrainingWorklist(HeldLearningExtractions records) : ITrainingWorklist
{
    public Task<IReadOnlyList<LearningCandidate>> CandidatesAsync(CancellationToken cancellationToken)
        => Task.FromResult<IReadOnlyList<LearningCandidate>>(
        [
            .. records.All()
                .Where(record => record.State is LearningExtractionState.Done && record.ReadThrough > TimeSpan.Zero && record.Programme.IsAnime)
                .Select(record => new LearningCandidate(record.Programme.MemberAs(record.RecordingId), record.ReadThrough)),
        ]);
}

internal sealed class Counted(int stopAt, int whenAsked = 0, Action? then = null)
{
    public int Asked { get; private set; }

    public Task<bool> AskedAsync(CancellationToken cancellationToken)
    {
        Asked++;

        if (Asked == whenAsked)
        {
            then?.Invoke();
        }

        return Task.FromResult(Asked < stopAt);
    }
}

internal sealed class ListedSkips : ISkipEventRepository
{
    private readonly HeldSkipEvents held = new();

    public List<IReadOnlyCollection<RecordingId>> Listed { get; } = [];

    public Task<bool> TakeAsync(SkipEvent skip, CancellationToken cancellationToken) => held.TakeAsync(skip, cancellationToken);

    public Task<IReadOnlyList<SkipEvent>> ListAsync(IReadOnlyCollection<RecordingId> recordings, CancellationToken cancellationToken)
    {
        Listed.Add(recordings);

        return held.ListAsync(recordings, cancellationToken);
    }
}

internal sealed class ListedSeeks : ISeekEventRepository
{
    private readonly HeldSeekEvents held = new();

    public List<IReadOnlyCollection<RecordingId>> Listed { get; } = [];

    public Task<bool> TakeAsync(SeekEvent seek, CancellationToken cancellationToken) => held.TakeAsync(seek, cancellationToken);

    public Task<IReadOnlyList<SeekEvent>> ListAsync(IReadOnlyCollection<RecordingId> recordings, CancellationToken cancellationToken)
    {
        Listed.Add(recordings);

        return held.ListAsync(recordings, cancellationToken);
    }
}
