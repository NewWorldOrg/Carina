using Carina.Domain.Quality;
using Carina.Domain.Recordings;
using Carina.Infrastructure.Persistence;
using Carina.Infrastructure.Tests.Fixtures.Recordings;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Carina.Infrastructure.Tests.DbIntegration.Domain.Recordings;

[Trait("Category", "DbIntegration")]
public sealed class RecordingDisposalDomainServiceTests : IClassFixture<MigratedRepositoryDatabase>, IAsyncLifetime
{
    private const string AnotherWaitsForTheTurn =
        "SELECT EXISTS (SELECT 1 FROM pg_locks WHERE locktype = 'advisory' AND NOT granted "
        + "AND database = (SELECT oid FROM pg_database WHERE datname = current_database())) AS \"Value\"";

    private static readonly CancellationToken Cancel = CancellationToken.None;

    private static readonly OutputRoot Shelf = new("shelf-a-0a1b2c3d");

    private static readonly MoveTarget Room = new(Shelf, long.MaxValue, Int128.Zero);

    private readonly MigratedRepositoryDatabase database;

    private readonly Halt halt = new();

    private readonly ServiceProvider container;

    private Recording kept = null!;

    public RecordingDisposalDomainServiceTests(MigratedRepositoryDatabase database)
    {
        this.database = database;
        container = database.Infrastructure(services =>
        {
            RegisteredServices.Wrap<IRecordingMoveRepository>(services, inner => new MovesThatHalt(inner, halt));
            RegisteredServices.Wrap<IRecordingDirectory>(services, inner => new DirectoryThatHalts(inner, halt));
        });
    }

    public async Task InitializeAsync()
        => kept = (await RecordingMatrix.LaidAsync(
            container,
            [recording => RecordingMatrix.Settled(recording, RecordingOutcome.Complete)]))
            .First(recording => recording.OutputRoot.Equals(RecordingMatrix.Bulk));

    public async Task DisposeAsync() => await container.DisposeAsync();

    [Fact(DisplayName = "1.5 delete first: a move asked while the throwing away weighs the recording waits for the turn, and is then refused and writes no row")]
    public async Task AMoveAskedWhileTheRecordingIsWeighedWaitsAndIsRefused()
    {
        halt.At = Halt.Withdrawing;
        Task<RecordingDisposal> weighing = WeighAsync();
        await halt.Reached;

        Task<MoveAsked> asking = AskAsync();
        Assert.True(await WaitsForTheTurnAsync(asking));

        halt.Release();
        using RecordingDisposal weighed = await weighing;
        MoveAsked asked = await asking;

        Assert.Null(weighed.Refusal);
        Assert.Equal(MoveRefusal.BeingThrownAway, asked.Refusal);
        Assert.Empty(await RowsAsync());
    }

    [Fact(DisplayName = "a recording whose file was never found is weighed against the ledger: a file is expected on its disk while another recording with a file is there, and none once that one was switched to another disk and its source removed")]
    public async Task ARecordingWithoutAFileIsWeighedAgainstWhatTheLedgerHoldsOnItsDisk()
    {
        Recording never = (await RecordingMatrix.LaidAsync(
            container,
            [RecordingMatrix.EndedWithoutAFile, recording => RecordingMatrix.Settled(recording, RecordingOutcome.Complete)]))
            .Single(recording => recording.OutputRoot.Equals(RecordingMatrix.Bulk)
                && recording.OutcomeDetail.Any(detail => detail.Fault is RecordingFault.SizeUnobserved));
        IReadOnlyList<MoveCandidate> onBulk = await WithRowsAsync(moves => moves.OnDiskAsync(RecordingMatrix.Bulk, Cancel));
        MoveCandidate other = onBulk.Single(candidate => candidate.Bytes is not null);

        bool whileItIsThere = await ExpectsNoFileAsync(never.Id);
        await WithMovesAsync(service => service.AskAsync(MoveWish.These([other.Id]), Shelf, [Room], Cancel));
        RecordingMove copying = await WithMovesAsync(async service => await service.BeginAsync((await RowsAsync()).Single(), Cancel))
            ?? throw new InvalidOperationException("The copy this test needs was not begun.");
        Assert.True(await WithMovesAsync(service => service.SwitchAsync(copying, Cancel)));
        bool whileItsSourceIsThere = await ExpectsNoFileAsync(never.Id);
        RecordingMove switched = (await RowsAsync()).Single();
        Assert.True(await WithRowsAsync(moves => moves.StepAsync(switched, switched.Finished(switched.ChangedAt), Cancel)));
        bool onceItsSourceIsGone = await ExpectsNoFileAsync(never.Id);

        Assert.Equal((false, false, true), (whileItIsThere, whileItsSourceIsThere, onceItsSourceIsGone));
    }

    [Fact(DisplayName = "a recording that was written for an hour and whose file could not be seen when it ended, and one that wrote nothing beside it, both expect a file on their disk though the ledger holds no size there, so an empty root is taken for a lost mount")]
    public async Task AFileIsExpectedWhereARecordingWasWrittenThoughItsSizeWasNeverSeen()
    {
        Recording[] onBulk =
        [
            .. (await RecordingMatrix.LaidAsync(container, [RecordingMatrix.EndedUnweighed, RecordingMatrix.EndedWithoutAFile]))
                .Where(recording => recording.OutputRoot.Equals(RecordingMatrix.Bulk))
                .OrderByDescending(recording => recording.Written),
        ];

        Assert.Equal((false, false), (await ExpectsNoFileAsync(onBulk[0].Id), await ExpectsNoFileAsync(onBulk[1].Id)));
    }

    [Fact(DisplayName = "1.5 delete first: a copy the round begins while the throwing away weighs the recording waits for the turn, and is then not begun because its waiting row was withdrawn")]
    public async Task ACopyBegunWhileTheRecordingIsWeighedWaitsAndIsNotBegun()
    {
        await AskAsync();
        RecordingMove waiting = await RowAsync();
        halt.At = Halt.Withdrawing;
        Task<RecordingDisposal> weighing = WeighAsync();
        await halt.Reached;

        Task<RecordingMove?> beginning = WithMovesAsync(service => service.BeginAsync(waiting, Cancel));
        Assert.True(await WaitsForTheTurnAsync(beginning));

        halt.Release();
        using RecordingDisposal weighed = await weighing;

        Assert.Null(weighed.Refusal);
        Assert.Null(await beginning);
        Assert.Empty(await RowsAsync());
    }

    [Fact(DisplayName = "1.5 delete first: a switch the round makes while the throwing away weighs the recording waits for the turn; the throwing away is refused because the copy is under way, and then the switch is written")]
    public async Task ASwitchMadeWhileTheRecordingIsWeighedWaitsAndTheThrowingAwayIsRefused()
    {
        RecordingMove copying = await CopyingAsync();
        halt.At = Halt.Finding;
        Task<RecordingDisposal> weighing = WeighAsync();
        await halt.Reached;

        Task<bool> switching = WithMovesAsync(service => service.SwitchAsync(copying, Cancel));
        Assert.True(await WaitsForTheTurnAsync(switching));

        halt.Release();
        using RecordingDisposal weighed = await weighing;

        Assert.Equal(RecordingDisposalRefusal.BeingMoved, weighed.Refusal);
        Assert.True(await switching);
        Assert.Equal(Shelf, (await RecordingAsync())?.OutputRoot);
        Assert.Equal(RecordingMoveStep.Switched, (await RowAsync()).Step);
    }

    [Fact(DisplayName = "1.5 delete first: while the file is being taken off the disk, a move asked is refused and a copy is not begun; once the throwing away has let go, the move is asked")]
    public async Task WhileTheFileIsTakenAwayNoMoveIsAskedOrBegun()
    {
        await AskAsync();
        RecordingMove readBeforeTheDelete = await RowAsync();
        RecordingDisposal weighed = await WeighAsync();

        MoveAsked asked = await AskAsync();
        RecordingMove? begun = await WithMovesAsync(service => service.BeginAsync(readBeforeTheDelete, Cancel));

        Assert.Null(weighed.Refusal);
        Assert.Equal(MoveRefusal.BeingThrownAway, asked.Refusal);
        Assert.Null(begun);
        Assert.Empty(await RowsAsync());

        weighed.Dispose();

        Assert.Equal(new MoveAsked(null, Shelf, 1, 0), await AskAsync());
    }

    [Fact(DisplayName = "1.5 delete first: a move asked while the row is being taken away waits for the turn, and then finds no such recording")]
    public async Task AMoveAskedWhileTheRowIsTakenAwayWaitsAndFindsNoRecording()
    {
        using RecordingDisposal weighed = await WeighAsync();
        halt.At = Halt.Discarding;
        Task<RecordingDiscard> discarding = WithDisposalAsync(disposal => disposal.DiscardAsync(weighed, Cancel));
        await halt.Reached;

        Task<MoveAsked> asking = AskAsync();
        Assert.True(await WaitsForTheTurnAsync(asking));

        halt.Release();

        Assert.Equal(RecordingDiscard.Discarded, await discarding);
        Assert.Equal(MoveRefusal.NoSuchRecording, (await asking).Refusal);
        Assert.Null(await RecordingAsync());
        Assert.Empty(await RowsAsync());
    }

    [Fact(DisplayName = "1.5 move first: a throwing away asked while the move is being asked waits for the turn, and then withdraws the waiting row in the turn it weighs in and goes on")]
    public async Task AThrowingAwayAskedWhileTheMoveIsAskedWaitsAndWithdrawsTheWaitingRow()
    {
        halt.At = Halt.Asking;
        Task<MoveAsked> asking = AskAsync();
        await halt.Reached;

        Task<RecordingDisposal> weighing = WeighAsync();
        Assert.True(await WaitsForTheTurnAsync(weighing));

        halt.Release();
        MoveAsked asked = await asking;
        using RecordingDisposal weighed = await weighing;

        Assert.Equal(new MoveAsked(null, Shelf, 1, 0), asked);
        Assert.Null(weighed.Refusal);
        Assert.Equal(RecordingMatrix.Bulk, weighed.Recording?.OutputRoot);
        Assert.Empty(await RowsAsync());
    }

    [Fact(DisplayName = "1.5 move first: a throwing away asked while the copy is being begun waits for the turn, and is then refused because the copy is under way")]
    public async Task AThrowingAwayAskedWhileTheCopyIsBegunWaitsAndIsRefused()
    {
        await AskAsync();
        RecordingMove waiting = await RowAsync();
        halt.At = Halt.Stepping;
        Task<RecordingMove?> beginning = WithMovesAsync(service => service.BeginAsync(waiting, Cancel));
        await halt.Reached;

        Task<RecordingDisposal> weighing = WeighAsync();
        Assert.True(await WaitsForTheTurnAsync(weighing));

        halt.Release();

        Assert.Equal(RecordingMoveStep.Copying, (await beginning)?.Step);

        using RecordingDisposal weighed = await weighing;

        Assert.Equal(RecordingDisposalRefusal.BeingMoved, weighed.Refusal);
        Assert.Equal(RecordingMoveStep.Copying, (await RowAsync()).Step);
    }

    [Fact(DisplayName = "1.5 move first: a throwing away asked while the switch is being made waits for the turn, and is then refused because the recording's row was switched")]
    public async Task AThrowingAwayAskedWhileTheSwitchIsMadeWaitsAndIsRefused()
    {
        RecordingMove copying = await CopyingAsync();
        halt.At = Halt.Stepping;
        Task<bool> switching = WithMovesAsync(service => service.SwitchAsync(copying, Cancel));
        await halt.Reached;

        Task<RecordingDisposal> weighing = WeighAsync();
        Assert.True(await WaitsForTheTurnAsync(weighing));

        halt.Release();

        Assert.True(await switching);

        using RecordingDisposal weighed = await weighing;

        Assert.Equal(RecordingDisposalRefusal.BeingMoved, weighed.Refusal);
        Assert.Equal(RecordingMoveStep.Switched, (await RowAsync()).Step);
        Assert.Equal(Shelf, (await RecordingAsync())?.OutputRoot);
    }

    [Fact(DisplayName = "1.5 move first: once the move is done, the throwing away reads the disk the recording was moved to in the turn, and the recording's row takes the move's row with it")]
    public async Task OnceTheMoveIsDoneTheFileIsTakenFromTheDiskTheRecordingWasMovedTo()
    {
        RecordingMove copying = await CopyingAsync();
        await WithMovesAsync(service => service.SwitchAsync(copying, Cancel));
        RecordingMove switched = await RowAsync();
        await WithRowsAsync(moves => moves.StepAsync(switched, switched.Finished(RecordingMatrix.Taken), Cancel));

        using RecordingDisposal weighed = await WeighAsync();
        RecordingDiscard discard = await WithDisposalAsync(disposal => disposal.DiscardAsync(weighed, Cancel));

        Assert.Equal(Shelf, weighed.Recording?.OutputRoot);
        Assert.Equal(RecordingDiscard.Discarded, discard);
        Assert.Null(await RecordingAsync());
        Assert.Empty(await RowsAsync());
    }

    [Theory(DisplayName = "1.5: the row of a recording another process moved while its file was being taken away stays, whether that move is still under way or has ended")]
    [InlineData(false, RecordingDiscard.BeingMoved)]
    [InlineData(true, RecordingDiscard.OnAnotherDisk)]
    public async Task TheRowOfARecordingMovedByAnotherProcessStays(bool ended, RecordingDiscard expected)
    {
        using RecordingDisposal weighed = await WeighAsync();

        await using (ServiceProvider another = database.Infrastructure())
        {
            await MovedByAsync(another, ended);
        }

        RecordingDiscard discard = await WithDisposalAsync(disposal => disposal.DiscardAsync(weighed, Cancel));

        Assert.Equal(expected, discard);
        Assert.Equal(Shelf, (await RecordingAsync())?.OutputRoot);
    }

    private async Task MovedByAsync(ServiceProvider another, bool ended)
    {
        await using AsyncServiceScope scope = another.CreateAsyncScope();
        RecordingMoveDomainService service = scope.ServiceProvider.GetRequiredService<RecordingMoveDomainService>();
        IRecordingMoveRepository moves = scope.ServiceProvider.GetRequiredService<IRecordingMoveRepository>();

        await service.AskAsync(MoveWish.These([kept.Id]), Shelf, [Room], Cancel);
        RecordingMove copying = await service.BeginAsync((await moves.FindAsync(kept.Id, Cancel))!, Cancel)
            ?? throw new InvalidOperationException("The other process did not begin the copy this test needs.");
        await service.SwitchAsync(copying, Cancel);
        RecordingMove switched = (await moves.FindAsync(kept.Id, Cancel))!;

        if (ended)
        {
            await moves.StepAsync(switched, switched.Finished(RecordingMatrix.Taken), Cancel);
        }
    }

    private async Task<RecordingMove> CopyingAsync()
    {
        await AskAsync();

        return await WithMovesAsync(async service => await service.BeginAsync(await RowAsync(), Cancel))
            ?? throw new InvalidOperationException("The copy this test needs was not begun.");
    }

    private Task<MoveAsked> AskAsync()
        => WithMovesAsync(service => service.AskAsync(MoveWish.These([kept.Id]), Shelf, [Room], Cancel));

    private Task<RecordingDisposal> WeighAsync() => WithDisposalAsync(disposal => disposal.WeighAsync(kept.Id, Cancel));

    private async Task<bool> ExpectsNoFileAsync(RecordingId id)
    {
        using RecordingDisposal weighed = await WithDisposalAsync(disposal => disposal.WeighAsync(id, Cancel));

        return weighed.NoFileIsExpectedOnItsDisk;
    }

    private async Task<IReadOnlyList<RecordingMove>> RowsAsync() => await WithRowsAsync(moves => moves.ListAsync(Cancel));

    private async Task<RecordingMove> RowAsync()
        => (await RowsAsync()).Single(move => move.RecordingId.Equals(kept.Id));

    private async Task<Recording?> RecordingAsync()
    {
        await using AsyncServiceScope scope = container.CreateAsyncScope();

        return await scope.ServiceProvider.GetRequiredService<IRecordingRepository>().FindAsync(kept.Id, Cancel);
    }

    private async Task<T> WithMovesAsync<T>(Func<RecordingMoveDomainService, Task<T>> asked)
    {
        await using AsyncServiceScope scope = container.CreateAsyncScope();

        return await asked(scope.ServiceProvider.GetRequiredService<RecordingMoveDomainService>());
    }

    private async Task<T> WithDisposalAsync<T>(Func<RecordingDisposalDomainService, Task<T>> asked)
    {
        await using AsyncServiceScope scope = container.CreateAsyncScope();

        return await asked(scope.ServiceProvider.GetRequiredService<RecordingDisposalDomainService>());
    }

    private async Task<T> WithRowsAsync<T>(Func<IRecordingMoveRepository, Task<T>> asked)
    {
        await using AsyncServiceScope scope = container.CreateAsyncScope();

        return await asked(scope.ServiceProvider.GetRequiredService<IRecordingMoveRepository>());
    }

    private async Task<bool> WaitsForTheTurnAsync(Task other)
    {
        await using AsyncServiceScope watching = container.CreateAsyncScope();
        CarinaDbContext context = watching.ServiceProvider.GetRequiredService<CarinaDbContext>();

        for (int look = 0; look < 200 && !other.IsCompleted; look++)
        {
            if (await context.Database.SqlQueryRaw<bool>(AnotherWaitsForTheTurn).SingleAsync(Cancel))
            {
                return !other.IsCompleted;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(50), Cancel);
        }

        return false;
    }

    private sealed class Halt
    {
        public const string Finding = "finding";

        public const string Withdrawing = "withdrawing";

        public const string Asking = "asking";

        public const string Stepping = "stepping";

        public const string Discarding = "discarding";

        private readonly TaskCompletionSource reached = new(TaskCreationOptions.RunContinuationsAsynchronously);

        private readonly TaskCompletionSource released = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public string? At { get; set; }

        public Task Reached => reached.Task;

        public void Release()
        {
            At = null;
            released.TrySetResult();
        }

        public async Task PassAsync(string point)
        {
            if (!string.Equals(At, point, StringComparison.Ordinal))
            {
                return;
            }

            reached.TrySetResult();
            await released.Task;
        }
    }

    private sealed class MovesThatHalt(IRecordingMoveRepository inner, Halt halt) : IRecordingMoveRepository
    {
        public Task TakeTurnAsync(CancellationToken cancellationToken) => inner.TakeTurnAsync(cancellationToken);

        public Task<IReadOnlyList<RecordingMove>> ListAsync(CancellationToken cancellationToken) => inner.ListAsync(cancellationToken);

        public async Task<RecordingMove?> FindAsync(RecordingId recording, CancellationToken cancellationToken)
        {
            await halt.PassAsync(Halt.Finding);

            return await inner.FindAsync(recording, cancellationToken);
        }

        public Task<IReadOnlyDictionary<RecordingId, RecordingMove>> FindEachAsync(
            IReadOnlyCollection<RecordingId> recordings,
            CancellationToken cancellationToken)
            => inner.FindEachAsync(recordings, cancellationToken);

        public async Task<int> AskAsync(IReadOnlyList<RecordingMove> asked, CancellationToken cancellationToken)
        {
            await halt.PassAsync(Halt.Asking);

            return await inner.AskAsync(asked, cancellationToken);
        }

        public async Task<bool> StepAsync(RecordingMove before, RecordingMove after, CancellationToken cancellationToken)
        {
            await halt.PassAsync(Halt.Stepping);

            return await inner.StepAsync(before, after, cancellationToken);
        }

        public Task<bool> RemoveAsync(RecordingMove before, CancellationToken cancellationToken)
            => inner.RemoveAsync(before, cancellationToken);

        public async Task<bool> WithdrawAsync(RecordingId recording, CancellationToken cancellationToken)
        {
            await halt.PassAsync(Halt.Withdrawing);

            return await inner.WithdrawAsync(recording, cancellationToken);
        }

        public Task<int> ForgetAsync(OutputRoot from, RecordingMoveStep ended, CancellationToken cancellationToken)
            => inner.ForgetAsync(from, ended, cancellationToken);

        public Task<int> ForgetAsync(
            IReadOnlyCollection<RecordingId> recordings,
            RecordingMoveStep ended,
            CancellationToken cancellationToken)
            => inner.ForgetAsync(recordings, ended, cancellationToken);

        public Task<IReadOnlyList<MoveCandidate>> OnDiskAsync(OutputRoot disk, CancellationToken cancellationToken)
            => inner.OnDiskAsync(disk, cancellationToken);

        public Task<IReadOnlyList<MoveCandidate>> CandidatesAsync(IReadOnlyList<RecordingId> asked, CancellationToken cancellationToken)
            => inner.CandidatesAsync(asked, cancellationToken);
    }

    private sealed class DirectoryThatHalts(IRecordingDirectory inner, Halt halt) : IRecordingDirectory
    {
        public Task<RecordingErasureNote> NoteErasureAsync(
            RecordingId id,
            RecordingErasure erasure,
            DateTime at,
            CancellationToken cancellationToken)
            => inner.NoteErasureAsync(id, erasure, at, cancellationToken);

        public Task<RecordingListing> ListAsync(RecordingQuery query, QualityBands bands, CancellationToken cancellationToken)
            => inner.ListAsync(query, bands, cancellationToken);

        public Task<Recording?> FindAsync(RecordingId id, CancellationToken cancellationToken) => inner.FindAsync(id, cancellationToken);

        public Task<RecordingHalt> HaltAsync(RecordingId id, RecordingStopReason reason, DateTime at, CancellationToken cancellationToken)
            => inner.HaltAsync(id, reason, at, cancellationToken);

        public async Task<RecordingDiscard> DiscardAsync(RecordingId id, OutputRoot erasedFrom, CancellationToken cancellationToken)
        {
            await halt.PassAsync(Halt.Discarding);

            return await inner.DiscardAsync(id, erasedFrom, cancellationToken);
        }
    }
}
