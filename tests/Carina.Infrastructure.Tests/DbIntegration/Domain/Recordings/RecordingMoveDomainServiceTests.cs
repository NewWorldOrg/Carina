using Carina.Domain.Recordings;
using Carina.Domain.Reservations;
using Carina.Infrastructure.Tests.Fixtures.Recordings;

using Microsoft.Extensions.DependencyInjection;

namespace Carina.Infrastructure.Tests.DbIntegration.Domain.Recordings;

[Trait("Category", "DbIntegration")]
public sealed class RecordingMoveDomainServiceTests(MigratedRepositoryDatabase database)
    : IClassFixture<MigratedRepositoryDatabase>, IAsyncLifetime
{
    private static readonly CancellationToken Cancel = CancellationToken.None;

    private static readonly OutputRoot Shelf = new("shelf-a-0a1b2c3d");

    private readonly ServiceProvider container = database.Infrastructure();

    private Recording kept = null!;

    public async Task InitializeAsync()
        => kept = (await RecordingMatrix.LaidAsync(
            container,
            [recording => RecordingMatrix.Settled(recording, RecordingOutcome.Complete)]))
            .First(recording => recording.OutputRoot.Equals(RecordingMatrix.Bulk));

    public async Task DisposeAsync() => await container.DisposeAsync();

    [Fact(DisplayName = "7.1: an asking writes its rows for recordings the ledger holds and says how many it wrote, and the same asking again writes none")]
    public async Task AnAskingWritesItsRowsOnce()
    {
        MoveTarget shelf = new(Shelf, long.MaxValue, Int128.Zero);

        MoveAsked first = await WithAsync(service => service.AskAsync(MoveWish.These([kept.Id]), Shelf, [shelf], Cancel));
        MoveAsked again = await WithAsync(service => service.AskAsync(MoveWish.EverythingOn(RecordingMatrix.Bulk), Shelf, [shelf], Cancel));

        Assert.Equal(new MoveAsked(null, Shelf, 1, 0), first);
        Assert.Null(again.Refusal);
        RecordingMove row = Assert.Single(await RowsAsync(), move => move.RecordingId.Equals(kept.Id));
        Assert.Equal((RecordingMatrix.Bulk, Shelf, RecordingMoveStep.Waiting, kept.FileSizeObserved), (row.From, row.To, row.Step, row.Bytes));
    }

    [Fact(DisplayName = "7.2 step 5: the recording's row names the new disk and the move's row is switched, both written or neither")]
    public async Task TheSwitchWritesBothRows()
    {
        RecordingMove copying = await CopyingAsync();

        Assert.True(await WithAsync(service => service.SwitchAsync(copying, Cancel)));

        Assert.Equal(Shelf, (await RecordingAsync()).OutputRoot);
        Assert.Equal(RecordingMoveStep.Switched, (await RowAsync()).Step);

        Assert.True(await WithAsync(async service => await service.SwitchBackAsync(await RowAsync(), keepWhy: true, Cancel)));

        Assert.Equal(RecordingMatrix.Bulk, (await RecordingAsync()).OutputRoot);
        Assert.Equal(RecordingMoveDomainService.TargetLost, (await RowAsync()).WhyItFailed);
    }

    [Fact(DisplayName = "7.2 step 5: when the recording's row cannot be written, the move's row is not left switched, so a stop in the middle leaves the recording where its row says")]
    public async Task ASwitchThatCannotWriteTheRecordingLeavesTheMoveAsItWas()
    {
        RecordingMove copying = await CopyingAsync();

        await using ServiceProvider refusing = database.Infrastructure(services =>
            RegisteredServices.Wrap<IRecordingRepository>(services, inner => new RecordingsThatCannotBeSaved(inner)));
        await using AsyncServiceScope scope = refusing.CreateAsyncScope();
        RecordingMoveDomainService service = scope.ServiceProvider.GetRequiredService<RecordingMoveDomainService>();

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.SwitchAsync(copying, Cancel));

        Assert.Equal(RecordingMoveStep.Copying, (await RowAsync()).Step);
        Assert.Equal(RecordingMatrix.Bulk, (await RecordingAsync()).OutputRoot);
    }

    [Fact(DisplayName = "7.1: a recording the ledger holds as ended without its file being weighed is not asked to a disk that has less room than its whole window, and where it fits its row carries no size")]
    public async Task ARecordingThatEndedUnweighedIsNotAskedToADiskTooSmallForItsWindow()
    {
        Recording unweighed = (await RecordingMatrix.LaidAsync(container, [RecordingMatrix.EndedUnweighed]))
            .First(recording => recording.OutputRoot.Equals(RecordingMatrix.Bulk));
        long whole = (long)RecordingDemand
            .AtTheHeaviestRate(unweighed.ExpectedWindowStart, unweighed.ExpectedWindowEnd)
            .HeaviestBytes(unweighed.ExpectedWindowStart);

        MoveAsked tooMuch = await WithAsync(service => service.AskAsync(
            MoveWish.EverythingOn(RecordingMatrix.Bulk),
            Shelf,
            [new MoveTarget(Shelf, whole - 1, Int128.Zero)],
            Cancel));
        MovePlan? plan = await WithAsync(service => service.PlanAsync(
            MoveWish.These([unweighed.Id]),
            [new MoveTarget(Shelf, whole - 1, Int128.Zero)],
            Cancel));
        MoveAsked fits = await WithAsync(service => service.AskAsync(
            MoveWish.These([unweighed.Id]),
            Shelf,
            [new MoveTarget(Shelf, whole, Int128.Zero)],
            Cancel));

        Assert.Equal(0, unweighed.FileSizeObserved);
        Assert.Equal(MoveRefusal.NoRoom, tooMuch.Refusal);
        Assert.Equal([new MovePlanLine(Shelf, whole - 1, 1, whole, 1)], plan?.Targets);
        Assert.Equal(new MoveAsked(null, Shelf, 1, 0), fits);
        Assert.Null(Assert.Single(await RowsAsync()).Bytes);
    }

    private async Task<RecordingMove> CopyingAsync()
    {
        DateTime at = new(2026, 9, 2, 12, 0, 0, DateTimeKind.Utc);
        RecordingMove waiting = RecordingMove.Asked(kept.Id, RecordingMatrix.Bulk, Shelf, kept.FileSizeObserved, at);
        RecordingMove copying = waiting.Begun(at);

        await using AsyncServiceScope scope = container.CreateAsyncScope();
        IRecordingMoveRepository moves = scope.ServiceProvider.GetRequiredService<IRecordingMoveRepository>();

        Assert.Equal(1, await moves.AskAsync([waiting], Cancel));
        Assert.True(await moves.StepAsync(waiting, copying, Cancel));

        return copying;
    }

    private async Task<IReadOnlyList<RecordingMove>> RowsAsync()
    {
        await using AsyncServiceScope scope = container.CreateAsyncScope();

        return await scope.ServiceProvider.GetRequiredService<IRecordingMoveRepository>().ListAsync(Cancel);
    }

    private async Task<RecordingMove> RowAsync()
        => (await RowsAsync()).Single(move => move.RecordingId.Equals(kept.Id));

    private async Task<Recording> RecordingAsync()
    {
        await using AsyncServiceScope scope = container.CreateAsyncScope();

        return (await scope.ServiceProvider.GetRequiredService<IRecordingRepository>().FindAsync(kept.Id, Cancel))!;
    }

    private async Task<T> WithAsync<T>(Func<RecordingMoveDomainService, Task<T>> asked)
    {
        await using AsyncServiceScope scope = container.CreateAsyncScope();

        return await asked(scope.ServiceProvider.GetRequiredService<RecordingMoveDomainService>());
    }

    private sealed class RecordingsThatCannotBeSaved(IRecordingRepository inner) : IRecordingRepository
    {
        public Task<Recording?> FindAsync(RecordingId id, CancellationToken cancellationToken)
            => inner.FindAsync(id, cancellationToken);

        public Task<IReadOnlyList<Recording>> ListInFlightAsync(CancellationToken cancellationToken)
            => inner.ListInFlightAsync(cancellationToken);

        public Task<IReadOnlyList<Recording>> ListForReservationAsync(
            ReservationId reservationId,
            CancellationToken cancellationToken)
            => inner.ListForReservationAsync(reservationId, cancellationToken);

        public Task AddAsync(Recording recording, CancellationToken cancellationToken)
            => inner.AddAsync(recording, cancellationToken);

        public Task SaveAsync(Recording recording, CancellationToken cancellationToken)
            => Task.FromException(new InvalidOperationException("The ledger went away in the middle of the write."));
    }
}
