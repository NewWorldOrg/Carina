using Carina.Domain.Channels;
using Carina.Domain.Programmes;
using Carina.Domain.Recordings;
using Carina.Domain.Reservations;
using Carina.Infrastructure.Recordings;
using Carina.Infrastructure.Tests.Fixtures;
using Carina.Infrastructure.Tests.Fixtures.Recordings;
using Carina.TestSupport;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

using static Carina.Infrastructure.Tests.Fixtures.Recordings.RecordingTickFixture;

namespace Carina.Infrastructure.Tests.Unit.Infra.Recordings;

[Trait("Category", "Unit")]
public sealed class RecordingRetriesTests
{
    private static readonly RetryPolicy Policy = new(2, TimeSpan.FromMinutes(1));

    private static readonly CancellationToken Cancel = CancellationToken.None;

    [Fact]
    public async Task GivingUpIsWrittenWithTheReservationItIsAboutAndWhy()
    {
        RecordingTick due = Due(1);
        WrittenLines log = new();
        RefusalLedger ledger = new RefusalLedger { Log = log }.Knowing(due);
        FailedEarlier(ledger, due, TuneFailureKind.StreamMismatch);

        RetryVerdict verdict = await WeighAsync(ledger, due, new HeldProgrammes(), new RecordingDriver());

        Assert.Equal(RetryMove.GiveUp, verdict.Move);

        WrittenLine told = Assert.Single(log.Kept);

        Assert.Equal(LogLevel.Warning, told.Level);
        Assert.Equal(due.Id.Value, told.Value("Reservation"));
        Assert.Equal(RetryGiveUp.NotTransient, told.Value("Reason"));
        Assert.Equal(TuneFailureKind.StreamMismatch, told.Value("Structural"));
    }

    [Fact]
    public async Task GivingUpOnAReservationThatIsGoneNamesTheReservation()
    {
        RecordingTick due = Due(1);
        WrittenLines log = new();
        RefusalLedger ledger = new() { Log = log };
        FailedEarlier(ledger, due, TuneFailureKind.StreamMismatch);

        await WeighAsync(ledger, due, new HeldProgrammes(), new RecordingDriver());

        WrittenLine told = Assert.Single(log.Kept);

        Assert.Equal(LogLevel.Warning, told.Level);
        Assert.Contains("which is gone", told.Text, StringComparison.Ordinal);
        Assert.Equal(due.Id.Value, told.Value("Reservation"));
    }

    [Fact]
    public async Task AnAttemptForAReservationThatIsGoneNamesTheReservation()
    {
        RecordingTick due = Due(1);
        WrittenLines log = new();
        RefusalLedger ledger = new() { Log = log };

        await Retries(ledger, new HeldProgrammes(), new RecordingDriver())
            .TriedAsync(due.Id, RetryAttempt.Of(true, false, null), Airs, Cancel);

        WrittenLine told = Assert.Single(log.Kept);

        Assert.Equal(LogLevel.Warning, told.Level);
        Assert.Contains("which is gone", told.Text, StringComparison.Ordinal);
        Assert.Equal(due.Id.Value, told.Value("Reservation"));
    }

    [Fact]
    public async Task AGuideTheLedgerCouldNotReadIsAWarningCarryingTheExceptionAndTheReservation()
    {
        RecordingTick due = Due(1);
        WrittenLines log = new();
        RefusalLedger ledger = new RefusalLedger { Log = log }.Knowing(due);
        FailedEarlier(ledger, due, TuneFailureKind.NoLock);
        var failure = new DbUpdateException("the ledger was not there", (Exception?)null);

        await WeighAsync(ledger, due, new GuideThatThrows(failure), new RecordingDriver());

        WrittenLine told = Assert.Single(log.Saying("The guide could not be read"));

        Assert.Equal(LogLevel.Warning, told.Level);
        Assert.Same(failure, told.Thrown);
        Assert.Equal(due.Id.Value, told.Value("Reservation"));
    }

    [Fact]
    public async Task AGuideThatFailsSomeOtherWayReachesWhoeverAsked()
    {
        RecordingTick due = Due(1);
        RefusalLedger ledger = new RefusalLedger().Knowing(due);
        FailedEarlier(ledger, due, TuneFailureKind.NoLock);
        var failure = new InvalidOperationException("this is not the ledger failing");

        InvalidOperationException thrown = await Assert.ThrowsAsync<InvalidOperationException>(
            () => WeighAsync(ledger, due, new GuideThatThrows(failure), new RecordingDriver()));

        Assert.Same(failure, thrown);
    }

    [Fact]
    public async Task ADiskThatCannotBeWeighedReachesWhoeverAsked()
    {
        RecordingTick due = Due(1);
        WrittenLines log = new();
        RefusalLedger ledger = new RefusalLedger { Log = log }.Knowing(due);
        FailedEarlier(ledger, due, TuneFailureKind.NoLock);
        var failure = new InvalidOperationException("no storage");

        InvalidOperationException thrown = await Assert.ThrowsAsync<InvalidOperationException>(
            () => WeighAsync(ledger, due, new HeldProgrammes(), new RecordingDriver { RefusingStorage = failure }));

        Assert.Same(failure, thrown);
        Assert.Empty(log.Kept);
    }

    private static async Task<RetryVerdict> WeighAsync(
        RefusalLedger ledger,
        RecordingTick due,
        IAnnouncedProgrammes programmes,
        RecordingDriver driver)
    {
        RecordingRetries retries = Retries(ledger, programmes, driver);
        RetryHistory history = await retries.HistoryAsync(due.Id, Cancel)
            ?? throw new InvalidOperationException("This reservation has no failed start behind it.");

        return await retries.WeighAsync(due, history, Terrestrial, [], Airs.AddMinutes(2), Cancel);
    }

    private static RecordingRetries Retries(RefusalLedger ledger, IAnnouncedProgrammes programmes, RecordingDriver driver)
        => ledger.Retries(
            programmes,
            new DiskPrecheckService(new StorageMonitor(driver, new HeldMoment(Airs), StorageMonitorSettings.Default)),
            Settings,
            Policy);

    private static void FailedEarlier(RefusalLedger ledger, RecordingTick due, TuneFailureKind kind)
        => ledger.Outcomes.Standing(ReservationOutcome.Record(
            ReservationOutcomeId.New(),
            Planned(due),
            ReservationOutcomeKind.TuneFailure,
            kind,
            null,
            [RecordingFault.TuneFailed],
            [],
            Airs));

    private sealed class GuideThatThrows(Exception failure) : IAnnouncedProgrammes
    {
        public Task<Programme?> FindAsync(ProgrammeId id, CancellationToken cancellationToken)
            => Task.FromException<Programme?>(failure);

        public Task<DateTime?> HeardWholeAtAsync(int networkId, int serviceId, CancellationToken cancellationToken)
            => Task.FromException<DateTime?>(failure);
    }
}
