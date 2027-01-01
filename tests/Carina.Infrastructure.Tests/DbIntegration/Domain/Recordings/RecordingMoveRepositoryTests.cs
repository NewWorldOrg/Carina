using Carina.Domain.Recordings;
using Carina.Infrastructure.Persistence;
using Carina.Infrastructure.Tests.Fixtures.Recordings;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace Carina.Infrastructure.Tests.DbIntegration.Domain.Recordings;

[Trait("Category", "DbIntegration")]
public sealed class RecordingMoveRepositoryTests(MigratedRepositoryDatabase database)
    : IClassFixture<MigratedRepositoryDatabase>, IAsyncLifetime
{
    private static readonly DateTime Noon = new(2026, 9, 2, 12, 0, 0, DateTimeKind.Utc);

    private static readonly CancellationToken Cancel = CancellationToken.None;

    private static readonly OutputRoot Shelf = new("shelf-a-0a1b2c3d");

    private readonly ServiceProvider container = database.Infrastructure();

    private IReadOnlyList<Recording> kept = [];

    public async Task InitializeAsync()
        => kept = await RecordingMatrix.LaidAsync(
            container,
            [
                recording => RecordingMatrix.Settled(recording, RecordingOutcome.Complete),
                recording => RecordingMatrix.Settled(recording, RecordingOutcome.Complete),
                recording => recording,
            ]);

    public async Task DisposeAsync() => await container.DisposeAsync();

    private Recording OnBulk => kept.First(recording => recording.OutputRoot.Equals(RecordingMatrix.Bulk) && !recording.IsInFlight);

    private Recording AlsoOnBulk => kept.Last(recording => recording.OutputRoot.Equals(RecordingMatrix.Bulk) && !recording.IsInFlight);

    private Recording OnSpare => kept.First(recording => recording.OutputRoot.Equals(RecordingMatrix.Spare) && !recording.IsInFlight);

    [Fact(DisplayName = "a database nobody has asked to move anything in holds no move")]
    public async Task NothingIsMovedUntilSomebodyAsks()
        => Assert.Empty(await WithAsync(moves => moves.ListAsync(Cancel)));

    [Fact(DisplayName = "the moves are read back as asked, the one asked first before the one asked after it")]
    public async Task TheMovesAreReadBackInTheOrderTheyWereAsked()
    {
        int written = await WithAsync(moves => moves.AskAsync(
            [
                RecordingMove.Asked(AlsoOnBulk.Id, RecordingMatrix.Bulk, Shelf, null, Noon.AddMinutes(1)),
                RecordingMove.Asked(OnBulk.Id, RecordingMatrix.Bulk, Shelf, 1_000, Noon),
            ],
            Cancel));

        Assert.Equal(2, written);
        Assert.Equal(
            [
                (OnBulk.Id, "bulk", Shelf.Value, RecordingMoveStep.Waiting, null, 1_000L, Noon, Noon),
                (AlsoOnBulk.Id, "bulk", Shelf.Value, RecordingMoveStep.Waiting, null, (long?)null, Noon.AddMinutes(1), Noon.AddMinutes(1)),
            ],
            (await WithAsync(moves => moves.ListAsync(Cancel))).Select(Read));
        Assert.Equal(Read((await WithAsync(moves => moves.ListAsync(Cancel)))[0]), Read((await WithAsync(moves => moves.FindAsync(OnBulk.Id, Cancel)))!));
        Assert.Null(await WithAsync(moves => moves.FindAsync(OnSpare.Id, Cancel)));
    }

    [Fact(DisplayName = "9.3: the moves of the recordings named are read together, each under its recording, and one that has no move is not among them")]
    public async Task TheMovesOfTheRecordingsNamedAreReadTogether()
    {
        RecordingMove copying = await ReachedAsync(OnBulk, RecordingMoveStep.Copying);
        RecordingMove failed = await ReachedAsync(OnSpare, RecordingMoveStep.Failed);

        IReadOnlyDictionary<RecordingId, RecordingMove> read =
            await WithAsync(moves => moves.FindEachAsync([OnBulk.Id, AlsoOnBulk.Id, OnSpare.Id], Cancel));

        Assert.Equal(
            new[] { OnBulk.Id, OnSpare.Id }.OrderBy(id => id.Value),
            read.Keys.OrderBy(id => id.Value));
        Assert.Equal((Read(copying), Read(failed)), (Read(read[OnBulk.Id]), Read(read[OnSpare.Id])));
        Assert.Equal([OnSpare.Id], (await WithAsync(moves => moves.FindEachAsync([OnSpare.Id], Cancel))).Keys);
        Assert.Empty(await WithAsync(moves => moves.FindEachAsync([], Cancel)));
    }

    [Theory(DisplayName = "asking again for a recording whose move is under way writes nothing, and the move stays as it was")]
    [InlineData(RecordingMoveStep.Waiting)]
    [InlineData(RecordingMoveStep.Copying)]
    [InlineData(RecordingMoveStep.Switched)]
    public async Task AskingAgainWhileAMoveIsUnderWayWritesNothing(RecordingMoveStep reached)
    {
        RecordingMove standing = await ReachedAsync(OnBulk, reached);

        int written = await WithAsync(moves => moves.AskAsync(
            [RecordingMove.Asked(OnBulk.Id, RecordingMatrix.Bulk, new OutputRoot("shelf-b-11223344"), 5, Noon.AddHours(1))],
            Cancel));

        Assert.Equal(0, written);
        Assert.Equal([Read(standing)], (await WithAsync(moves => moves.ListAsync(Cancel))).Select(Read));
    }

    [Theory(DisplayName = "asking again for a recording whose move ended replaces the row that said how it ended")]
    [InlineData(RecordingMoveStep.Done)]
    [InlineData(RecordingMoveStep.Failed)]
    public async Task AskingAgainAfterAMoveEndedReplacesTheRow(RecordingMoveStep ended)
    {
        await ReachedAsync(OnSpare, ended);
        RecordingMove again = RecordingMove.Asked(OnSpare.Id, RecordingMatrix.Spare, RecordingMatrix.Bulk, 7, Noon.AddHours(1));

        int written = await WithAsync(moves => moves.AskAsync([again], Cancel));

        Assert.Equal(1, written);
        Assert.Equal([Read(again)], (await WithAsync(moves => moves.ListAsync(Cancel))).Select(Read));
    }

    [Fact(DisplayName = "a move is not written for a recording that is gone or that is no longer on the disk it is asked to leave")]
    public async Task AMoveIsOnlyWrittenForARecordingStillOnTheDiskItLeaves()
    {
        int written = await WithAsync(moves => moves.AskAsync(
            [
                RecordingMove.Asked(RecordingId.New(), RecordingMatrix.Bulk, Shelf, 1, Noon),
                RecordingMove.Asked(OnSpare.Id, RecordingMatrix.Bulk, Shelf, 1, Noon),
            ],
            Cancel));

        Assert.Equal(0, written);
        Assert.Empty(await WithAsync(moves => moves.ListAsync(Cancel)));
    }

    [Fact(DisplayName = "a step is written only while the row is as it was read, so two writers never both take the same step")]
    public async Task AStepIsWrittenOnlyWhileTheRowIsAsItWasRead()
    {
        RecordingMove waiting = await ReachedAsync(OnBulk, RecordingMoveStep.Waiting);
        RecordingMove copying = waiting.Begun(Noon.AddMinutes(1));

        Assert.True(await WithAsync(moves => moves.StepAsync(waiting, copying, Cancel)));
        Assert.False(await WithAsync(moves => moves.StepAsync(waiting, copying, Cancel)));
        Assert.Equal([Read(copying)], (await WithAsync(moves => moves.ListAsync(Cancel))).Select(Read));
    }

    [Fact(DisplayName = "a copy that was told to stop after it was read is not put back to wait by the writer that read it before")]
    public async Task AStopWrittenMeanwhileIsNotWrittenOver()
    {
        RecordingMove copying = await ReachedAsync(OnBulk, RecordingMoveStep.Copying);
        RecordingMove stopping = copying.ToBeStopped(Noon.AddMinutes(5));
        Assert.True(await WithAsync(moves => moves.StepAsync(copying, stopping, Cancel)));

        Assert.False(await WithAsync(moves => moves.StepAsync(copying, copying.PutBack(Noon.AddMinutes(6)), Cancel)));
        Assert.False(await WithAsync(moves => moves.RemoveAsync(copying, Cancel)));
        Assert.True((await WithAsync(moves => moves.FindAsync(OnBulk.Id, Cancel)))!.StopAsked);
        Assert.True(await WithAsync(moves => moves.RemoveAsync(stopping, Cancel)));
        Assert.Empty(await WithAsync(moves => moves.ListAsync(Cancel)));
    }

    [Fact(DisplayName = "7.4 stop: a copy told to stop that is put back to wait is read back as told to stop, and is begun again as such")]
    public async Task AStopIsKeptOnAMovePutBackToWait()
    {
        RecordingMove copying = await ReachedAsync(OnBulk, RecordingMoveStep.Copying);
        RecordingMove stopping = copying.ToBeStopped(Noon.AddMinutes(5));
        RecordingMove putBack = stopping.PutBack(Noon.AddMinutes(6));
        await WithAsync(moves => moves.StepAsync(copying, stopping, Cancel));

        Assert.True(await WithAsync(moves => moves.StepAsync(stopping, putBack, Cancel)));

        RecordingMove waiting = (await WithAsync(moves => moves.FindAsync(OnBulk.Id, Cancel)))!;

        Assert.Equal((RecordingMoveStep.Waiting, true), (waiting.Step, waiting.StopAsked));
        Assert.True(await WithAsync(moves => moves.StepAsync(waiting, waiting.Begun(Noon.AddMinutes(7)), Cancel)));
        Assert.True((await WithAsync(moves => moves.FindAsync(OnBulk.Id, Cancel)))!.StopAsked);
    }

    [Fact(DisplayName = "a waiting move is withdrawn once, and one already being copied or switched is not withdrawn")]
    public async Task OnlyAWaitingMoveIsWithdrawn()
    {
        await ReachedAsync(OnBulk, RecordingMoveStep.Waiting);
        await ReachedAsync(AlsoOnBulk, RecordingMoveStep.Copying);
        await ReachedAsync(OnSpare, RecordingMoveStep.Switched);

        Assert.True(await WithAsync(moves => moves.WithdrawAsync(OnBulk.Id, Cancel)));
        Assert.False(await WithAsync(moves => moves.WithdrawAsync(OnBulk.Id, Cancel)));
        Assert.False(await WithAsync(moves => moves.WithdrawAsync(AlsoOnBulk.Id, Cancel)));
        Assert.False(await WithAsync(moves => moves.WithdrawAsync(OnSpare.Id, Cancel)));
        Assert.Equal(
            [RecordingMoveStep.Copying, RecordingMoveStep.Switched],
            (await WithAsync(moves => moves.ListAsync(Cancel))).Select(move => move.Step).Order());
    }

    [Fact(DisplayName = "the moves of one step that leave one disk are forgotten together, and those of other disks and steps stay")]
    public async Task TheMovesOfOneStepThatLeaveOneDiskAreForgottenTogether()
    {
        await ReachedAsync(OnBulk, RecordingMoveStep.Done);
        await ReachedAsync(AlsoOnBulk, RecordingMoveStep.Failed);
        await ReachedAsync(OnSpare, RecordingMoveStep.Done);

        Assert.Equal(1, await WithAsync(moves => moves.ForgetAsync(RecordingMatrix.Bulk, RecordingMoveStep.Done, Cancel)));
        Assert.Equal(
            [(AlsoOnBulk.Id, RecordingMoveStep.Failed), (OnSpare.Id, RecordingMoveStep.Done)],
            (await WithAsync(moves => moves.ListAsync(Cancel)))
                .Select(move => (move.RecordingId, move.Step))
                .OrderBy(row => row.Step == RecordingMoveStep.Done));
    }

    [Fact(DisplayName = "9.3: the moves of one step of the recordings named are forgotten together, and those of other recordings and steps stay")]
    public async Task TheMovesOfOneStepOfTheRecordingsNamedAreForgottenTogether()
    {
        await ReachedAsync(OnBulk, RecordingMoveStep.Failed);
        await ReachedAsync(AlsoOnBulk, RecordingMoveStep.Copying);
        await ReachedAsync(OnSpare, RecordingMoveStep.Failed);

        Assert.Equal(
            1,
            await WithAsync(moves => moves.ForgetAsync(
                [OnBulk.Id, AlsoOnBulk.Id, RecordingId.New()],
                RecordingMoveStep.Failed,
                Cancel)));
        Assert.Equal(
            new[] { (AlsoOnBulk.Id, RecordingMoveStep.Copying), (OnSpare.Id, RecordingMoveStep.Failed) }.OrderBy(row => row.Item1.Value),
            (await WithAsync(moves => moves.ListAsync(Cancel)))
                .Select(move => (move.RecordingId, move.Step))
                .OrderBy(row => row.RecordingId.Value));
        Assert.Equal(0, await WithAsync(moves => moves.ForgetAsync([], RecordingMoveStep.Failed, Cancel)));
    }

    [Fact(DisplayName = "throwing a recording away takes the row of its move with it")]
    public async Task TheRowOfAMoveGoesWithItsRecording()
    {
        await ReachedAsync(OnBulk, RecordingMoveStep.Failed);

        await using (AsyncServiceScope scope = container.CreateAsyncScope())
        {
            Guid id = OnBulk.Id.Value;
            await scope.ServiceProvider.GetRequiredService<CarinaDbContext>().Database
                .ExecuteSqlInterpolatedAsync($"DELETE FROM recording WHERE id = {id}", Cancel);
        }

        Assert.Empty(await WithAsync(moves => moves.ListAsync(Cancel)));
    }

    [Fact(DisplayName = "the recordings on a disk are read with their size, and one still being written with its window and no size")]
    public async Task TheRecordingsOnADiskAreReadWithWhatAMoveNeeds()
    {
        IReadOnlyList<MoveCandidate> onBulk = await WithAsync(moves => moves.OnDiskAsync(RecordingMatrix.Bulk, Cancel));

        Assert.Equal(
            kept.Where(recording => recording.OutputRoot.Equals(RecordingMatrix.Bulk))
                .Select(recording => (recording.Id, recording.FileSizeObserved, recording.IsInFlight))
                .OrderBy(row => row.Id.Value),
            onBulk.Select(candidate => (candidate.Id, candidate.Bytes, candidate.InFlight)).OrderBy(row => row.Id.Value));
        Assert.All(
            onBulk,
            candidate => Assert.Equal(
                (RecordingMatrix.Bulk, RecordingMatrix.Began, RecordingMatrix.Ended),
                (candidate.Disk, candidate.WindowStart, candidate.WindowEnd)));
        Assert.Contains(onBulk, candidate => candidate is { InFlight: true, Bytes: null });
        Assert.Empty(await WithAsync(moves => moves.OnDiskAsync(Shelf, Cancel)));
    }

    [Fact(DisplayName = "a recording that ended without its file being weighed is read with no size, and one that ended with nothing in its file with a size of nothing")]
    public async Task ARecordingThatEndedUnweighedIsReadWithNoSize()
    {
        IReadOnlyList<Recording> laid = await RecordingMatrix.LaidAsync(
            container,
            [RecordingMatrix.EndedUnweighed, recording => RecordingMatrix.Settled(recording, RecordingOutcome.Failed)]);
        Recording[] onBulk = [.. laid.Where(recording => recording.OutputRoot.Equals(RecordingMatrix.Bulk))];
        Recording unweighed = onBulk.Single(recording => recording.OutcomeDetail.Any(detail => detail.Fault is RecordingFault.SizeUnobserved));
        Recording empty = onBulk.Single(recording => !recording.Id.Equals(unweighed.Id));
        (RecordingId Id, long? Bytes, bool InFlight)[] expected =
            [.. new[] { (unweighed.Id, (long?)null, false), (empty.Id, (long?)0, false) }.OrderBy(row => row.Id.Value)];

        IReadOnlyList<MoveCandidate> read = await WithAsync(moves => moves.OnDiskAsync(RecordingMatrix.Bulk, Cancel));
        IReadOnlyList<MoveCandidate> named = await WithAsync(moves => moves.CandidatesAsync([unweighed.Id, empty.Id], Cancel));

        Assert.Equal((0L, 0L), (unweighed.FileSizeObserved, empty.FileSizeObserved));
        Assert.Equal(expected, read.Select(candidate => (candidate.Id, candidate.Bytes, candidate.InFlight)).OrderBy(row => row.Id.Value));
        Assert.Equal(expected, named.Select(candidate => (candidate.Id, candidate.Bytes, candidate.InFlight)).OrderBy(row => row.Id.Value));
    }

    [Fact(DisplayName = "a recording without a size is read as one that may have left a file when it was written for a while or nobody watched it to its end, and as one that left none when it wrote nothing")]
    public async Task ARecordingWithoutASizeIsReadAsOneThatMayHaveLeftAFile()
    {
        IReadOnlyList<Recording> laid = await RecordingMatrix.LaidAsync(
            container,
            [RecordingMatrix.EndedUnweighed, RecordingMatrix.LeftUnwatched, RecordingMatrix.EndedWithoutAFile]);
        RecordingId nothingWritten = laid
            .Where(recording => recording.OutputRoot.Equals(RecordingMatrix.Bulk))
            .Single(recording => recording.Written == TimeSpan.Zero && recording.Outcome is RecordingOutcome.Failed
                && recording.OutcomeDetail.Any(detail => detail.Fault is RecordingFault.DiskExhausted))
            .Id;

        IReadOnlyList<MoveCandidate> read = await WithAsync(moves => moves.OnDiskAsync(RecordingMatrix.Bulk, Cancel));

        Assert.All(read, candidate => Assert.Null(candidate.Bytes));
        Assert.Equal(
            read.Select(candidate => (candidate.Id, !candidate.Id.Equals(nothingWritten))),
            read.Select(candidate => (candidate.Id, candidate.MayHaveLeftAFile)));
    }

    [Fact(DisplayName = "the recordings named are read wherever they are, and a name no recording has is simply not among them")]
    public async Task TheRecordingsNamedAreReadWhereverTheyAre()
    {
        IReadOnlyList<MoveCandidate> named = await WithAsync(
            moves => moves.CandidatesAsync([OnSpare.Id, RecordingId.New(), OnBulk.Id], Cancel));

        Assert.Equal(
            new[] { (OnBulk.Id, RecordingMatrix.Bulk), (OnSpare.Id, RecordingMatrix.Spare) }.OrderBy(row => row.Id.Value),
            named.Select(candidate => (candidate.Id, candidate.Disk)).OrderBy(row => row.Id.Value));
    }

    [Fact(DisplayName = "a second writer waits for the turn of the first, so two askings never both find the same disk free to leave")]
    public async Task ASecondWriterWaitsForTheTurnOfTheFirst()
    {
        await using AsyncServiceScope first = container.CreateAsyncScope();
        await using AsyncServiceScope second = container.CreateAsyncScope();
        CarinaDbContext holding = first.ServiceProvider.GetRequiredService<CarinaDbContext>();
        await using IDbContextTransaction held = await holding.Database.BeginTransactionAsync(Cancel);
        await Moves(first).TakeTurnAsync(Cancel);

        Task waiting = Task.Run(
            async () =>
            {
                CarinaDbContext later = second.ServiceProvider.GetRequiredService<CarinaDbContext>();
                await using IDbContextTransaction turn = await later.Database.BeginTransactionAsync(Cancel);
                await Moves(second).TakeTurnAsync(Cancel);
                await turn.CommitAsync(Cancel);
            },
            Cancel);

        Assert.NotSame(waiting, await Task.WhenAny(waiting, Task.Delay(TimeSpan.FromMilliseconds(300), Cancel)));

        await held.CommitAsync(Cancel);
        await waiting.WaitAsync(TimeSpan.FromSeconds(30), Cancel);
    }

    private async Task<RecordingMove> ReachedAsync(Recording recording, RecordingMoveStep reached)
    {
        OutputRoot to = recording.OutputRoot.Equals(RecordingMatrix.Bulk) ? Shelf : RecordingMatrix.Bulk;
        RecordingMove waiting = RecordingMove.Asked(recording.Id, recording.OutputRoot, to, recording.FileSizeObserved, Noon);
        RecordingMove at = reached switch
        {
            RecordingMoveStep.Waiting => waiting,
            RecordingMoveStep.Copying => waiting.Begun(Noon),
            RecordingMoveStep.Switched => waiting.Begun(Noon).InPlace(Noon),
            RecordingMoveStep.Done => waiting.Begun(Noon).InPlace(Noon).Finished(Noon),
            _ => waiting.GivenUp("copyFailed", Noon),
        };

        Assert.Equal(1, await WithAsync(moves => moves.AskAsync([waiting], Cancel)));
        Assert.True(reached is RecordingMoveStep.Waiting || await WithAsync(moves => moves.StepAsync(waiting, at, Cancel)));

        return at;
    }

    private static IRecordingMoveRepository Moves(AsyncServiceScope scope)
        => scope.ServiceProvider.GetRequiredService<IRecordingMoveRepository>();

    private async Task<T> WithAsync<T>(Func<IRecordingMoveRepository, Task<T>> asked)
    {
        await using AsyncServiceScope scope = container.CreateAsyncScope();

        return await asked(Moves(scope));
    }

    private static (RecordingId Id, string From, string To, RecordingMoveStep Step, string? Reason, long? Bytes, DateTime AskedAt, DateTime ChangedAt) Read(
        RecordingMove move)
        => (move.RecordingId, move.From.Value, move.To.Value, move.Step, move.Reason, move.Bytes, move.AskedAt, move.ChangedAt);
}
