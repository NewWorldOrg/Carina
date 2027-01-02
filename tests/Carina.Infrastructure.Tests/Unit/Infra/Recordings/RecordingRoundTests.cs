using Carina.Domain.Base;
using Carina.Domain.Channels;
using Carina.Domain.Driver;
using Carina.Domain.Programmes;
using Carina.Domain.Recordings;
using Carina.Domain.Reservations;
using Carina.Infrastructure.Logs;
using Carina.Infrastructure.Recordings;
using Carina.Infrastructure.Tests.Fixtures;
using Carina.Infrastructure.Tests.Fixtures.Recordings;
using Carina.TestSupport;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using Puppis.Contracts;

using static Carina.Infrastructure.Tests.Fixtures.Recordings.RecordingTickFixture;

using EventId = Carina.Domain.Programmes.EventId;
using HeldRecordings = Carina.Infrastructure.Tests.Fixtures.Recordings.HeldRecordings;

namespace Carina.Infrastructure.Tests.Unit.Infra.Recordings;

[Trait("Category", "Unit")]
public sealed class RecordingRoundTests
{
    private const long RoomForTheOneStarting = 3_681_562_500L;

    private const long RoomForItAndTheOneAlreadyRunning = 6_156_562_500L;

    private const long Plenty = 900_000_000_000L;

    private const string DiskA = "disk-a-0000000a";

    private const string DiskB = "disk-b-0000000b";

    private static readonly RetryPolicy Policy = new(2, TimeSpan.FromMinutes(1));

    private static readonly DriverCall<SessionSnapshot> WouldNotLock =
        DriverCall<SessionSnapshot>.Refused(new DriverProblem(SessionRefusalTitles.NoLock, []));

    [Fact]
    public async Task WhatIsOverIsStoppedBeforeWhatIsDueIsStarted()
    {
        var recordings = new HeldRecordings();
        recordings.Rows.Add(InFlight(Airs.AddMinutes(-30), Airs));

        var driver = new RecordingDriver();
        RecordingRun run = await Round(Holding(Due(1)), recordings, driver).RunAsync(CancellationToken.None);

        Assert.Single(run.Stopped);
        Assert.Single(run.Started);
        Assert.StartsWith("stop:", driver.Log[0], StringComparison.Ordinal);
        Assert.True(
            driver.Log.FindIndex(entry => entry.StartsWith("stop:", StringComparison.Ordinal))
            < driver.Log.FindIndex(entry => entry.StartsWith("start:", StringComparison.Ordinal)),
            "The tick reached for a tuner before it let go of the one the finished recording was holding.");
    }

    [Fact]
    public async Task ARecordingIsStoppedTheInstantItsWindowCloses()
    {
        Assert.Single(await Stopping(Airs));
        Assert.Single(await Stopping(Airs.AddTicks(-1)));
        Assert.Empty(await Stopping(Airs.AddTicks(1)));
    }

    [Fact]
    public async Task TheStopSaysWhyItIsStopping()
    {
        var recordings = new HeldRecordings();
        recordings.Rows.Add(InFlight(Airs.AddMinutes(-30), Airs));

        var driver = new RecordingDriver();

        await Round(Holding(), recordings, driver).RunAsync(CancellationToken.None);

        Assert.Equal("the window this recording was promised has closed", Assert.Single(driver.StopReasons));
    }

    [Fact]
    public async Task TheStoppedRecordingIsTheOneTheDriverWasToldAbout()
    {
        var recordings = new HeldRecordings();
        Recording over = InFlight(Airs.AddMinutes(-30), Airs);
        recordings.Rows.Add(over);

        var driver = new RecordingDriver();

        await Round(Holding(), recordings, driver).RunAsync(CancellationToken.None);

        Assert.Equal($"stop:rec-{over.Id.Wire}", Assert.Single(driver.Log));
        Assert.Equal(Airs, over.AbortedAt);
        Assert.Equal(over.Id, Assert.Single(recordings.Saved));
    }

    [Fact]
    public async Task AStopTheDriverNeverHeardIsLeftForTheNextTick()
    {
        var recordings = new HeldRecordings();
        Recording over = InFlight(Airs.AddMinutes(-30), Airs);
        recordings.Rows.Add(over);

        var driver = new RecordingDriver
        {
            RefusesToStop = DriverCall<SessionSnapshot>.Unreachable("the socket was not there"),
        };

        RecordingRun run = await Round(Holding(), recordings, driver).RunAsync(CancellationToken.None);

        Assert.Empty(run.Stopped);
        Assert.Null(over.AbortedAt);
        Assert.Empty(recordings.Saved);
    }

    [Fact]
    public async Task ARecordingAlreadyAskedToStopIsNotAskedAgain()
    {
        var recordings = new HeldRecordings();
        Recording over = InFlight(Airs.AddMinutes(-30), Airs);
        over.Abort(Airs);
        recordings.Rows.Add(over);

        var driver = new RecordingDriver();
        RecordingRun run = await Round(Holding(), recordings, driver).RunAsync(CancellationToken.None);

        Assert.Empty(run.Stopped);
        Assert.Empty(driver.Log);
    }

    [Fact]
    public async Task NothingIsStartedWithoutWinningTheClaim()
    {
        RecordingTick due = Due(1);
        PlannedReservations reservations = Holding(due);
        reservations.Unclaimable.Add(due.Id.Value);

        var recordings = new HeldRecordings();
        var driver = new RecordingDriver();
        RecordingRun run = await Round(reservations, recordings, driver).RunAsync(CancellationToken.None);

        Assert.Empty(run.Started);
        Assert.Empty(recordings.Rows);
        Assert.DoesNotContain(driver.Log, entry => entry.StartsWith("start:", StringComparison.Ordinal));
        Assert.Equal(RecordingRefusalKind.ClaimLostToAnother, Assert.Single(run.Refused).Kind);
    }

    [Fact]
    public async Task AChannelThatCannotBeTunedIsNeverClaimed()
    {
        PlannedReservations reservations = Holding(Due(1));
        var driver = new RecordingDriver();

        RecordingRun run = await Round(
            reservations,
            new HeldRecordings(),
            driver,
            TuningResolution.Refused(TuningRefusal.NoSelectedChannel)).RunAsync(CancellationToken.None);

        Assert.Empty(reservations.Claimed);
        Assert.Empty(driver.Log);
        Assert.Equal(RecordingRefusalKind.TuningRefused, Assert.Single(run.Refused).Kind);
    }

    [Fact]
    public async Task EveryWayTheDirectoryCanRefuseIsReportedAsTheClassItWas()
    {
        TuningRefusal[] refusals = [.. Enum.GetValues<TuningRefusal>().Where(refusal => refusal is not TuningRefusal.None)];
        List<TuningRefusal> reported = [];

        foreach (TuningRefusal refusal in refusals)
        {
            RecordingRun run = await Round(
                Holding(Due(1)),
                new HeldRecordings(),
                new RecordingDriver(),
                TuningResolution.Refused(refusal)).RunAsync(CancellationToken.None);

            reported.Add(Assert.Single(run.Refused).Refusal);
        }

        Assert.NotEmpty(refusals);
        Assert.Equal(refusals, reported);
        Assert.Equal(refusals.Length, reported.Distinct().Count());
    }

    [Fact]
    public async Task TheDriverIsAskedForASessionOnlyAfterTheClaimIsWon()
    {
        RecordingTick due = Due(1);
        PlannedReservations reservations = Holding(due);
        var driver = new RecordingDriver();

        await Round(reservations, new HeldRecordings(), driver).RunAsync(CancellationToken.None);

        Assert.Equal(due.Id, Assert.Single(reservations.Claimed));
        Assert.Single(driver.Started);
    }

    [Fact]
    public async Task ADriverThatWouldNotStartTheSessionGetsTheClaimGivenBack()
    {
        RecordingTick due = Due(1);
        PlannedReservations reservations = Holding(due);
        var recordings = new HeldRecordings();
        var driver = new RecordingDriver
        {
            RefusesToStart = DriverCall<SessionSnapshot>.Refused(
                new DriverProblem(SessionRefusalTitles.NoDeviceFree, [])),
        };

        RecordingRun run = await Round(reservations, recordings, driver).RunAsync(CancellationToken.None);

        Assert.Equal(due.Id, Assert.Single(reservations.Released));
        Assert.Empty(recordings.Rows);
        Assert.Empty(run.Started);
    }

    [Theory]
    [InlineData("noDeviceFree", RecordingRefusalKind.TunerContended)]
    [InlineData("deviceBusy", RecordingRefusalKind.TunerContended)]
    [InlineData("unknownOutputRoot", RecordingRefusalKind.DriverRefused)]
    [InlineData("outputUnavailable", RecordingRefusalKind.DriverRefused)]
    [InlineData("draining", RecordingRefusalKind.DriverRefused)]
    public async Task ARefusalTheDriverNamedIsClassifiedByWhatItSaid(string title, RecordingRefusalKind expected)
    {
        var driver = new RecordingDriver
        {
            RefusesToStart = DriverCall<SessionSnapshot>.Refused(new DriverProblem(title, [])),
        };

        RecordingRefusal refusal = Assert.Single(
            (await Round(Holding(Due(1)), new HeldRecordings(), driver).RunAsync(CancellationToken.None)).Refused);

        Assert.Equal(expected, refusal.Kind);
        Assert.Equal(title, refusal.Note);
        Assert.Equal(TuningRefusal.None, refusal.Refusal);
    }

    [Fact]
    public async Task ADriverNobodyCouldReachIsNotTheSameAsOneThatRefused()
    {
        var driver = new RecordingDriver
        {
            RefusesToStart = DriverCall<SessionSnapshot>.Unreachable("the socket was not there"),
        };

        RecordingRefusal refusal = Assert.Single(
            (await Round(Holding(Due(1)), new HeldRecordings(), driver).RunAsync(CancellationToken.None)).Refused);

        Assert.Equal(RecordingRefusalKind.DriverUnreachable, refusal.Kind);
    }

    [Fact]
    public async Task WhatTheDriverIsAskedForNamesTheRecordingAndTheRoomItGoesIn()
    {
        var recordings = new HeldRecordings();
        var driver = new RecordingDriver();

        await Round(Holding(Due(1)), recordings, driver).RunAsync(CancellationToken.None);

        StartSessionRequest asked = Assert.Single(driver.Started);
        Recording written = Assert.Single(recordings.Rows);

        Assert.Equal(SessionPurpose.Recording, asked.Purpose);
        Assert.Equal($"rec-{written.Id.Wire}", asked.SessionId.Value);
        Assert.Equal(written.Id.Wire, asked.RecordingId);
        Assert.Equal("primary", asked.OutputRoot);
        Assert.Equal(new DateTimeOffset(Airs.AddMinutes(30)), asked.EndsAt);
        Assert.Equal(TuneSystem.IsdbT, asked.Tune!.System);
        Assert.Equal(27, asked.Tune.IsdbT!.PhysicalChannel);
        Assert.Empty(asked.Validate(new DateTimeOffset(Airs)));
    }

    [Fact]
    public async Task TheRowTheTickWritesHoldsTheWindowThePromiseLeavesForTheRecording()
    {
        var recordings = new HeldRecordings();

        await Round(Holding(Due(1)), recordings, new RecordingDriver()).RunAsync(CancellationToken.None);

        Recording written = Assert.Single(recordings.Rows);

        Assert.Equal(new DateTime(2026, 8, 26, 20, 0, 15, DateTimeKind.Utc), written.ExpectedWindowStart);
        Assert.Equal(new DateTime(2026, 8, 26, 20, 30, 0, DateTimeKind.Utc), written.ExpectedWindowEnd);
        Assert.Equal(Airs, written.StartedAtActual);
    }

    [Fact]
    public async Task WhatTheReservationKnewAboutTheProgrammeIsCopiedIntoTheRecording()
    {
        var recordings = new HeldRecordings();
        RecordingTick due = Due(1);

        await Round(Holding(due), recordings, new RecordingDriver()).RunAsync(CancellationToken.None);

        Recording written = Assert.Single(recordings.Rows);

        Assert.Equal(due.Id, written.ReservationId);
        Assert.Equal(due.Programme, written.Programme);
        Assert.Equal("A programme", written.SnapshotName);
        Assert.Equal("What it is about", written.SnapshotSummary);
        Assert.Equal("Every detail of it", written.SnapshotExtended);
        Assert.Equal(new DateTime(2026, 8, 26, 14, 0, 0, DateTimeKind.Utc), written.CapturedAt);
        Assert.Equal(BroadcastGroupRole.Standalone, written.BroadcastGroupRole);
        Assert.Equal("adapter0", written.TunerDeviceId!.Value);
        Assert.Equal($"{written.Id.Wire}.ts", written.FileName.Value);
        Assert.Equal("primary", written.OutputRoot.Value);
    }

    [Fact]
    public async Task ADriverThatNamedNoTunerStillHasItsRecordingWrittenDown()
    {
        var recordings = new HeldRecordings();
        var driver = new RecordingDriver { DeviceId = string.Empty };

        await Round(Holding(Due(1)), recordings, driver).RunAsync(CancellationToken.None);

        Assert.Null(Assert.Single(recordings.Rows).TunerDeviceId);
    }

    [Fact]
    public async Task TheDiskIsWeighedBeforeTheSessionIsAskedFor()
    {
        var driver = new RecordingDriver();

        await Round(Holding(Due(1)), new HeldRecordings(), driver).RunAsync(CancellationToken.None);

        Assert.Equal(2, driver.Log.Count);
        Assert.Equal("storage", driver.Log[0]);
        Assert.StartsWith("start:", driver.Log[1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task ARootWithNoRoomLeftIsWrittenDownAndTheRecordingStartsAnyway()
    {
        var recordings = new HeldRecordings();
        var driver = new RecordingDriver { FreeBytes = 0 };

        RecordingRun run = await Round(Holding(Due(1)), recordings, driver).RunAsync(CancellationToken.None);

        Recording written = Assert.Single(recordings.Rows);
        OutcomeDetail reason = Assert.Single(written.OutcomeDetail);

        Assert.Single(run.Started);
        Assert.Equal(RecordingFault.RefusedByDiskPrecheck, reason.Fault);
        Assert.Equal(string.Empty, reason.Note);
        Assert.Equal(Airs, reason.NoticedAt);
    }

    [Fact]
    public async Task ARootWithRoomLeavesNothingToWriteDown()
    {
        var recordings = new HeldRecordings();

        await Round(Holding(Due(1)), recordings, new RecordingDriver()).RunAsync(CancellationToken.None);

        Assert.Empty(Assert.Single(recordings.Rows).OutcomeDetail);
    }

    [Fact]
    public async Task WhatIsAlreadyRunningIsWeighedBesideWhatIsStarting()
    {
        IReadOnlyList<Recording> running = [InFlight(Airs.AddMinutes(-10), Airs.AddMinutes(20))];

        Assert.Empty(await Weighing([], free: RoomForTheOneStarting));
        Assert.Single(await Weighing(running, free: RoomForTheOneStarting));
        Assert.Empty(await Weighing(running, free: RoomForItAndTheOneAlreadyRunning));
    }

    [Fact]
    public async Task TheRoomAskedForIsTheRoomTheEstimateNeedsAndNoMore()
    {
        var running = new List<Recording> { InFlight(Airs.AddMinutes(-10), Airs.AddMinutes(20)) };

        Assert.Empty(await Weighing(running, free: 6_156_562_500L));
        Assert.Single(await Weighing(running, free: 6_156_562_499L));
        Assert.Single(await Weighing(running, free: 5_511_562_500L));
    }

    [Fact]
    public async Task ARecordingThisTickStoppedIsNoLongerOneThatIsRunning()
    {
        Assert.Empty(await Instead(Airs));
        Assert.Single(await Instead(Airs.AddTicks(1)));
    }

    [Fact]
    public async Task ARecordingThisTickStoppedLeavesTheDiskRoomForTheNextOne()
    {
        IReadOnlyList<Recording> stopping = [InFlight(Airs.AddMinutes(-30), Airs)];

        Assert.Empty(await Weighing(stopping, free: RoomForTheOneStarting));
        Assert.Single(await Weighing(stopping, free: RoomForTheOneStarting - 1));
    }

    [Fact]
    public async Task AReservationAlreadyInFlightIsNotStartedAgain()
    {
        PlannedReservations reservations = Holding(Due(1, startedAt: Airs.AddMinutes(-5)));
        var driver = new RecordingDriver();

        RecordingRun run = await Round(reservations, new HeldRecordings(), driver)
            .RunAsync(CancellationToken.None);

        Assert.Empty(run.Started);
        Assert.Empty(run.Refused);
        Assert.Empty(reservations.Claimed);
        Assert.Empty(driver.Log);
    }

    [Fact]
    public async Task EachReservationThatIsDueGetsItsOwnRecording()
    {
        var recordings = new HeldRecordings();

        RecordingRun run = await Round(Holding(Due(1), Due(2)), recordings, new RecordingDriver())
            .RunAsync(CancellationToken.None);

        Assert.Equal(2, run.Started.Count);
        Assert.Equal(2, recordings.Rows.Count);
        Assert.Equal(2, recordings.Rows.Select(row => row.Id).Distinct().Count());
        Assert.Equal(2, recordings.Rows.Select(row => row.FileName).Distinct().Count());
    }

    [Fact]
    public async Task ALedgerThatWillNotTakeTheRowStopsTheSessionAndGivesTheClaimBack()
    {
        RecordingTick due = Due(1);
        PlannedReservations reservations = Holding(due);
        var recordings = new HeldRecordings
        {
            RefusingToAdd = new InvalidOperationException("the ledger would not take it"),
        };
        var driver = new RecordingDriver();

        RecordingRun run = await Round(reservations, recordings, driver).RunAsync(CancellationToken.None);

        Assert.Equal(due.Id, Assert.Single(reservations.Claimed));
        Assert.Equal(due.Id, Assert.Single(reservations.Released));
        Assert.Empty(recordings.Rows);
        Assert.Empty(run.Started);
        Assert.Equal(RecordingRefusalKind.StartAbandoned, Assert.Single(run.Refused).Kind);

        StartSessionRequest asked = Assert.Single(driver.Started);

        Assert.Equal(asked.SessionId, Assert.Single(driver.Stopped));
        Assert.Equal(
            "the ledger would not take the row this session belongs to",
            Assert.Single(driver.StopReasons));
    }

    [Fact]
    public async Task AnythingThatThrowsBeforeTheDriverWasAskedGivesTheClaimBackWithoutStoppingAnything()
    {
        RecordingTick due = Due(1, until: Airs.AddMinutes(30));
        PlannedReservations reservations = Holding(due);
        var driver = new RecordingDriver { RefusingStorage = new InvalidOperationException("no storage") };

        RecordingRun run = await Round(reservations, new HeldRecordings(), driver).RunAsync(CancellationToken.None);

        Assert.Equal(due.Id, Assert.Single(reservations.Released));
        Assert.Empty(driver.Started);
        Assert.Empty(driver.Stopped);
        Assert.Equal(RecordingRefusalKind.StartAbandoned, Assert.Single(run.Refused).Kind);
    }

    [Fact]
    public async Task OneReservationThatCouldNotBeStartedDoesNotStopTheNextOne()
    {
        RecordingTick first = Due(1);
        RecordingTick second = Due(2);
        PlannedReservations reservations = Holding(first, second);
        var recordings = new HeldRecordings
        {
            RefusingToAdd = new InvalidOperationException("the ledger would not take it"),
            RefusingToAddOnce = true,
        };
        var driver = new RecordingDriver();

        RecordingRun run = await Round(reservations, recordings, driver).RunAsync(CancellationToken.None);

        Assert.Single(run.Started);
        Assert.Equal(second.Id, Assert.Single(recordings.Rows).ReservationId);
        Assert.Equal(RecordingRefusalKind.StartAbandoned, Assert.Single(run.Refused).Kind);
    }

    [Fact]
    public async Task ADriverThatDidNotAnswerIsAskedWhetherTheSessionStandsBeforeTheClaimIsGivenBack()
    {
        RecordingTick due = Due(1);
        PlannedReservations reservations = Holding(due);
        var recordings = new HeldRecordings();
        var driver = new RecordingDriver
        {
            RefusesToStart = DriverCall<SessionSnapshot>.Unreachable("the answer never came"),
            HoldsWhatItStarted = true,
        };

        RecordingRun run = await Round(reservations, recordings, driver).RunAsync(CancellationToken.None);

        Recording written = Assert.Single(recordings.Rows);

        Assert.Equal(Assert.Single(driver.Started).SessionId, Assert.Single(driver.Asked));
        Assert.Empty(reservations.Released);
        Assert.Equal(written.Id, Assert.Single(run.Started));
        Assert.Empty(run.Unconfirmed);
        Assert.Equal("adapter0", written.TunerDeviceId!.Value);
    }

    [Fact]
    public async Task ADriverThatSaysItHoldsNoSuchSessionGetsTheClaimBack()
    {
        RecordingTick due = Due(1);
        PlannedReservations reservations = Holding(due);
        var recordings = new HeldRecordings();
        var driver = new RecordingDriver
        {
            RefusesToStart = DriverCall<SessionSnapshot>.Unreachable("the answer never came"),
            HoldsWhatItStarted = false,
        };

        RecordingRun run = await Round(reservations, recordings, driver).RunAsync(CancellationToken.None);

        Assert.Equal(due.Id, Assert.Single(reservations.Released));
        Assert.Empty(recordings.Rows);
        Assert.Equal(RecordingRefusalKind.DriverUnreachable, Assert.Single(run.Refused).Kind);
    }

    [Fact]
    public async Task ASessionNobodyCanAskAboutIsWrittenDownRatherThanLeftForASecondAttempt()
    {
        RecordingTick due = Due(1);
        PlannedReservations reservations = Holding(due);
        var recordings = new HeldRecordings();
        var driver = new RecordingDriver
        {
            RefusesToStart = DriverCall<SessionSnapshot>.Unreachable("the answer never came"),
            AnswersWhenAsked = DriverCall<SessionSnapshot>.Unreachable("still nothing"),
        };

        RecordingRun run = await Round(reservations, recordings, driver).RunAsync(CancellationToken.None);

        Recording written = Assert.Single(recordings.Rows);

        Assert.Empty(reservations.Released);
        Assert.Equal(written.Id, Assert.Single(run.Started));
        Assert.Equal(written.Id, Assert.Single(run.Unconfirmed));
        Assert.Null(written.TunerDeviceId);
        Assert.Equal($"{written.Id.Wire}.ts", written.FileName.Value);
    }

    [Fact]
    public async Task ARefusedStartIsNotAskedAboutTwice()
    {
        var driver = new RecordingDriver
        {
            RefusesToStart = DriverCall<SessionSnapshot>.Refused(
                new DriverProblem(SessionRefusalTitles.NoDeviceFree, [])),
        };

        await Round(Holding(Due(1)), new HeldRecordings(), driver).RunAsync(CancellationToken.None);

        Assert.Empty(driver.Asked);
    }

    [Fact]
    public async Task ARecordingStartedThisTickIsWeighedAgainstTheDiskForTheNextOne()
    {
        IReadOnlyList<IReadOnlyList<OutcomeDetail>> forOne = await StartingTwo(RoomForTheOneStarting);

        Assert.Empty(forOne[0]);
        Assert.Equal(
            RecordingFault.RefusedByDiskPrecheck,
            Assert.Single(forOne[1]).Fault);

        IReadOnlyList<IReadOnlyList<OutcomeDetail>> forBoth = await StartingTwo(RoomForTheOneStarting * 2);

        Assert.Empty(forBoth[0]);
        Assert.Empty(forBoth[1]);
    }

    [Fact]
    public async Task AStopThatNeverLandedKeepsTheClaimRatherThanGuessingNothingStands()
    {
        RecordingTick due = Due(1);
        PlannedReservations reservations = Holding(due);
        var recordings = new HeldRecordings
        {
            RefusingToAdd = new InvalidOperationException("the ledger would not take it"),
        };
        var driver = new RecordingDriver
        {
            RefusesToStop = DriverCall<SessionSnapshot>.Unreachable("the socket went away too"),
        };

        RecordingRun run = await Round(reservations, recordings, driver).RunAsync(CancellationToken.None);

        Assert.Single(driver.Stopped);
        Assert.Empty(reservations.Released);
        Assert.Single(run.Unconfirmed);
        Assert.Equal(RecordingRefusalKind.StartAbandoned, Assert.Single(run.Refused).Kind);
    }

    [Fact]
    public async Task AnUndoThatItselfThrowsLeavesTheClaimHeldAndTheTickRunning()
    {
        RecordingTick first = Due(1);
        RecordingTick second = Due(2);
        PlannedReservations reservations = Holding(first, second);
        var recordings = new HeldRecordings
        {
            RefusingToAdd = new InvalidOperationException("the ledger would not take it"),
            RefusingToAddOnce = true,
        };
        var failure = new DbUpdateException("the ledger was not there either", (Exception?)null);
        reservations.RefusingToRelease = failure;
        var driver = new RecordingDriver();
        WrittenLines log = new();

        RecordingRun run = await Round(reservations, recordings, driver, log: log).RunAsync(CancellationToken.None);

        Assert.Empty(reservations.Released);
        Assert.Single(run.Unconfirmed);
        Assert.Single(run.Started);
        Assert.Equal(second.Id, Assert.Single(recordings.Rows).ReservationId);

        WrittenLine told = Assert.Single(log.Starting("Reservation " + first.Id.Value + " could not be put back"));

        Assert.Equal(LogLevel.Error, told.Level);
        Assert.Same(failure, told.Thrown);
        Assert.Equal(first.Id.Value, told.Value("Reservation"));
        Assert.Equal(Assert.Single(driver.Stopped).Value, told.Value("Session"));
    }

    [Fact(DisplayName = "an undo that throws something the ledger does not throw is an error naming the reservation, and the round goes on")]
    public async Task AnUndoThatThrowsSomethingTheLedgerDoesNotThrowIsAnErrorNamingTheReservationAndTheRoundGoesOn()
    {
        RecordingTick due = Due(1);
        var recordings = new HeldRecordings
        {
            RefusingToAdd = new InvalidOperationException("the ledger would not take it"),
        };
        var broken = new InvalidOperationException("the stop came apart");
        var driver = new RecordingDriver { ThrowingOnStop = broken };
        WrittenLines log = new();

        RecordingRun run = await Round(Holding(due), recordings, driver, log: log).RunAsync(CancellationToken.None);

        WrittenLine told = Assert.Single(log.Saying("could not be taken through this tick"));

        Assert.Empty(run.Started);
        Assert.Equal(LogLevel.Error, told.Level);
        Assert.Same(broken, told.Thrown);
        Assert.Equal(due.Id.Value, told.Value("Reservation"));
    }

    [Fact(DisplayName = "a reservation whose failed start cannot be weighed for another attempt is an error naming it, and the next reservation of the tick still starts")]
    public async Task AReservationWhoseRetryCannotBeWeighedDoesNotStopTheNextOneFromStarting()
    {
        RecordingTick first = Due(1);
        RecordingTick second = Due(2);
        WrittenLines log = new();
        RefusalLedger ledger = new RefusalLedger { Log = log }.Knowing(first, second);
        ledger.Outcomes.Standing(ReservationOutcome.Record(
            ReservationOutcomeId.New(),
            ledger.Reservations.Held.Single(held => held.Id.Equals(first.Id)),
            ReservationOutcomeKind.TuneFailure,
            TuneFailureKind.NoLock,
            null,
            [RecordingFault.TuneFailed],
            [],
            Airs.AddMinutes(-5)));
        var broken = new InvalidOperationException("the guide came apart");
        var recordings = new HeldRecordings();
        TroublesAlreadyTold told = new();

        RecordingRun run = await Round(
                Holding(first, second),
                recordings,
                new RecordingDriver(),
                ledger: ledger,
                programmes: new GuideThatBreaksFor(first.Programme.Id, broken),
                log: log,
                told: told)
            .RunAsync(CancellationToken.None);

        WrittenLine failed = Assert.Single(log.At(LogLevel.Error));

        Assert.Equal(second.Id, Assert.Single(recordings.Rows).ReservationId);
        Assert.Single(run.Started);
        Assert.Empty(run.Refused);
        Assert.Same(broken, failed.Thrown);
        Assert.Equal(first.Id.Value, failed.Value("Reservation"));
        Assert.Contains("could not be taken through this tick", failed.Text, StringComparison.Ordinal);

        await Round(
                Holding(first),
                recordings,
                new RecordingDriver(),
                ledger: ledger,
                programmes: new GuideThatBreaksFor(first.Programme.Id, broken),
                log: log,
                told: told)
            .RunAsync(CancellationToken.None);

        Assert.Single(log.At(LogLevel.Error));
        Assert.Single(log.Saying("could not be taken through this tick"), line => line.Level is LogLevel.Debug);
    }

    [Fact]
    public async Task ARecordingThatStartsIsWrittenDownWithItsReservationItsTunerAndItsEnd()
    {
        RecordingTick due = Due(1);
        var recordings = new HeldRecordings();
        WrittenLines log = new();

        await Round(Holding(due), recordings, new RecordingDriver(), log: log).RunAsync(CancellationToken.None);

        Recording written = Assert.Single(recordings.Rows);
        WrittenLine told = Assert.Single(log.Kept);

        Assert.Equal(LogLevel.Information, told.Level);
        Assert.Null(told.Thrown);
        Assert.StartsWith("Recording " + written.Id.Wire + " started for reservation", told.Text, StringComparison.Ordinal);
        Assert.Equal(written.Id.Wire, told.Value("Recording"));
        Assert.Equal(due.Id.Value, told.Value("Reservation"));
        Assert.Equal("adapter0", told.Value("Tuner"));
        Assert.Equal(written.ExpectedWindowEnd, told.Value("EndsAt"));
    }

    [Fact]
    public async Task ARecordingStoppedBecauseItsWindowClosedIsWrittenDown()
    {
        var recordings = new HeldRecordings();
        Recording over = InFlight(Airs.AddMinutes(-30), Airs);
        recordings.Rows.Add(over);
        WrittenLines log = new();

        await Round(Holding(), recordings, new RecordingDriver(), log: log).RunAsync(CancellationToken.None);

        WrittenLine told = Assert.Single(log.Kept);

        Assert.Equal(LogLevel.Information, told.Level);
        Assert.Equal("Recording " + over.Id.Wire + " was asked to stop because its window closed.", told.Text);
        Assert.Equal(over.Id.Wire, told.Value("Recording"));
    }

    [Fact]
    public async Task AStopTheDriverDidNotTakeIsAWarningOnceAndThenQuietUntilItLands()
    {
        var recordings = new HeldRecordings();
        Recording over = InFlight(Airs.AddMinutes(-30), Airs);
        recordings.Rows.Add(over);
        var driver = new RecordingDriver
        {
            RefusesToStop = DriverCall<SessionSnapshot>.Unreachable("the socket was not there"),
        };
        WrittenLines log = new();
        TroublesAlreadyTold told = new();

        await Round(Holding(), recordings, driver, log: log, told: told).RunAsync(CancellationToken.None);
        await Round(Holding(), recordings, driver, log: log, told: told).RunAsync(CancellationToken.None);

        WrittenLine warned = Assert.Single(log.Kept);

        Assert.Equal(LogLevel.Warning, warned.Level);
        Assert.Equal(over.Id.Wire, warned.Value("Recording"));
        Assert.Equal(DriverCallOutcome.Unreachable, warned.Value("Outcome"));
        Assert.Equal("the socket was not there", warned.Value("Reason"));
        Assert.Single(log.At(LogLevel.Debug));

        driver.RefusesToStop = null;

        await Round(Holding(), recordings, driver, log: log, told: told).RunAsync(CancellationToken.None);

        Assert.Equal([LogLevel.Warning, LogLevel.Information], log.Kept.Select(line => line.Level));
    }

    [Fact(DisplayName = "a stop the driver could not be reached for carries the exception of the call")]
    public async Task AStopTheDriverCouldNotBeReachedForCarriesTheExceptionOfTheCall()
    {
        var recordings = new HeldRecordings();
        recordings.Rows.Add(InFlight(Airs.AddMinutes(-30), Airs));
        var cause = new IOException("the pipe broke");
        var driver = new RecordingDriver
        {
            RefusesToStop = DriverCall<SessionSnapshot>.Unreachable("the socket was not there", cause),
        };
        WrittenLines log = new();

        await Round(Holding(), recordings, driver, log: log).RunAsync(CancellationToken.None);

        WrittenLine warned = Assert.Single(log.Kept);

        Assert.Equal(LogLevel.Warning, warned.Level);
        Assert.Same(cause, warned.Thrown);
    }

    [Fact(DisplayName = "a reservation the driver could not be reached for is refused with the exception of the call")]
    public async Task AReservationTheDriverCouldNotBeReachedForIsRefusedWithTheExceptionOfTheCall()
    {
        var cause = new IOException("the pipe broke");
        var driver = new RecordingDriver
        {
            RefusesToStart = DriverCall<SessionSnapshot>.Unreachable("the socket was not there", cause),
            HoldsWhatItStarted = false,
        };

        RecordingRun run = await Round(Holding(Due(1)), new HeldRecordings(), driver).RunAsync(CancellationToken.None);

        RecordingRefusal refusal = Assert.Single(run.Refused);

        Assert.Equal(RecordingRefusalKind.DriverUnreachable, refusal.Kind);
        Assert.Same(cause, refusal.Cause);
    }

    [Fact(DisplayName = "the reservations still to start are named on the run, and one already in flight is not among them")]
    public async Task TheReservationsStillToStartAreNamedOnTheRun()
    {
        RecordingTick waiting = Due(1);
        RecordingTick running = Due(2, startedAt: Airs.AddMinutes(-1));

        RecordingRun run = await Round(Holding(waiting, running), new HeldRecordings(), new RecordingDriver())
            .RunAsync(CancellationToken.None);

        Assert.Equal([waiting.Id], run.DueToStart);
    }

    [Fact]
    public async Task AStartThatThrowsIsAnErrorCarryingTheExceptionOnceAndQuietWhileItFailsTheSameWay()
    {
        RecordingTick due = Due(1);
        var failure = new InvalidOperationException("the ledger would not take it");
        var recordings = new HeldRecordings { RefusingToAdd = failure };
        WrittenLines log = new();
        TroublesAlreadyTold told = new();

        await Round(Holding(due), recordings, new RecordingDriver(), log: log, told: told)
            .RunAsync(CancellationToken.None);
        await Round(Holding(due), recordings, new RecordingDriver(), log: log, told: told)
            .RunAsync(CancellationToken.None);

        WrittenLine failed = Assert.Single(log.Kept);

        Assert.Equal(LogLevel.Error, failed.Level);
        Assert.Same(failure, failed.Thrown);
        Assert.Equal(due.Id.Value, failed.Value("Reservation"));

        WrittenLine again = Assert.Single(log.At(LogLevel.Debug));

        Assert.Same(failure, again.Thrown);
        Assert.Equal(due.Id.Value, again.Value("Reservation"));
    }

    [Fact]
    public async Task AStartThatThrowsAheadOfItsTimeIsWrittenDownTooThoughNothingIsRefusedYet()
    {
        RecordingTick due = Due(1);
        var failure = new InvalidOperationException("the ledger would not take it");
        var recordings = new HeldRecordings { RefusingToAdd = failure };
        WrittenLines log = new();

        RecordingRun run = await Round(Holding(due), recordings, new RecordingDriver(), at: Airs.AddSeconds(-5), log: log)
            .RunAsync(CancellationToken.None);

        Assert.Empty(run.Refused);

        WrittenLine failed = Assert.Single(log.Kept);

        Assert.Equal(LogLevel.Error, failed.Level);
        Assert.Same(failure, failed.Thrown);
        Assert.Equal(due.Id.Value, failed.Value("Reservation"));
    }

    [Fact]
    public async Task ASessionThatCouldNotBeStoppedAfterAFailedStartIsAWarningNamingItAndItsReservation()
    {
        RecordingTick due = Due(1);
        var recordings = new HeldRecordings
        {
            RefusingToAdd = new InvalidOperationException("the ledger would not take it"),
        };
        var cause = new IOException("the pipe broke");
        var driver = new RecordingDriver
        {
            RefusesToStop = DriverCall<SessionSnapshot>.Unreachable("the socket went away too", cause),
        };
        WrittenLines log = new();

        await Round(Holding(due), recordings, driver, log: log).RunAsync(CancellationToken.None);

        WrittenLine warned = Assert.Single(log.At(LogLevel.Warning));

        Assert.Same(cause, warned.Thrown);
        Assert.Equal(due.Id.Value, warned.Value("Reservation"));
        Assert.Equal(Assert.Single(driver.Stopped).Value, warned.Value("Session"));
        Assert.Equal(DriverCallOutcome.Unreachable, warned.Value("Outcome"));
        Assert.Equal("the socket went away too", warned.Value("Reason"));
        Assert.Single(log.At(LogLevel.Error));
    }

    [Fact]
    public async Task ARecordingWrittenDownWithoutTheDriverConfirmingItIsAWarningThatSaysWhy()
    {
        RecordingTick due = Due(1);
        var recordings = new HeldRecordings();
        var cause = new IOException("the pipe broke");
        var driver = new RecordingDriver
        {
            RefusesToStart = DriverCall<SessionSnapshot>.Unreachable("the answer never came", cause),
            AnswersWhenAsked = DriverCall<SessionSnapshot>.Unreachable("still nothing"),
        };
        WrittenLines log = new();

        await Round(Holding(due), recordings, driver, log: log).RunAsync(CancellationToken.None);

        Recording written = Assert.Single(recordings.Rows);
        WrittenLine warned = Assert.Single(log.Kept);

        Assert.Equal(LogLevel.Warning, warned.Level);
        Assert.Same(cause, warned.Thrown);
        Assert.Equal(written.Id.Wire, warned.Value("Recording"));
        Assert.Equal(due.Id.Value, warned.Value("Reservation"));
        Assert.Equal("the answer never came", warned.Value("Reason"));
    }

    [Fact]
    public async Task ATickThatWasCancelledWritesNoFailureOfAStart()
    {
        var driver = new RecordingDriver { ThrowingOnStart = new OperationCanceledException() };
        WrittenLines log = new();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Round(Holding(Due(1)), new HeldRecordings(), driver, log: log).RunAsync(CancellationToken.None));

        Assert.Empty(log.At(LogLevel.Error));
    }

    [Fact]
    public async Task ASessionTheStartCallThrewOverIsStillStopped()
    {
        RecordingTick due = Due(1);
        PlannedReservations reservations = Holding(due);
        var driver = new RecordingDriver
        {
            ThrowingOnStart = new InvalidOperationException("the request came apart"),
        };

        RecordingRun run = await Round(reservations, new HeldRecordings(), driver).RunAsync(CancellationToken.None);

        Assert.Equal(Assert.Single(driver.Started).SessionId, Assert.Single(driver.Stopped));
        Assert.Equal(due.Id, Assert.Single(reservations.Released));
        Assert.Empty(run.Unconfirmed);
        Assert.Equal(RecordingRefusalKind.StartAbandoned, Assert.Single(run.Refused).Kind);
    }

    [Fact]
    public async Task ATickThatWasCancelledSaysSoRatherThanCallingItARefusal()
    {
        RecordingTick due = Due(1);
        PlannedReservations reservations = Holding(due);
        var driver = new RecordingDriver
        {
            ThrowingOnStart = new OperationCanceledException("the host is going down"),
        };

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => Round(reservations, new HeldRecordings(), driver).RunAsync(CancellationToken.None));

        Assert.Equal(due.Id, Assert.Single(reservations.Released));
        Assert.Single(driver.Stopped);
    }

    [Fact]
    public async Task GivingAClaimBackNeverRidesOnTheTokenTheTickWasGiven()
    {
        PlannedReservations reservations = Holding(Due(1));
        var driver = new RecordingDriver
        {
            RefusesToStart = DriverCall<SessionSnapshot>.Refused(
                new DriverProblem(SessionRefusalTitles.UnknownOutputRoot, [])),
        };
        using var cancellable = new CancellationTokenSource();

        RecordingRun run = await Round(reservations, new HeldRecordings(), driver).RunAsync(cancellable.Token);

        Assert.True(cancellable.Token.CanBeCanceled);
        Assert.False(Assert.Single(reservations.ReleaseTokens).CanBeCanceled);
        Assert.Equal(RecordingRefusalKind.DriverRefused, Assert.Single(run.Refused).Kind);
    }

    [Fact]
    public async Task NothingTheUndoDoesRidesOnTheTokenTheTickWasGiven()
    {
        PlannedReservations reservations = Holding(Due(1));
        var recordings = new HeldRecordings
        {
            RefusingToAdd = new InvalidOperationException("the ledger would not take it"),
        };
        var driver = new RecordingDriver();
        using var cancellable = new CancellationTokenSource();

        await Round(reservations, recordings, driver).RunAsync(cancellable.Token);

        Assert.False(Assert.Single(driver.StopTokens).CanBeCanceled);
        Assert.False(Assert.Single(reservations.ReleaseTokens).CanBeCanceled);
    }

    [Fact]
    public async Task TheSoundIsTakenFromWhatTheGuideAnnouncesWhenTheRecordingStarts()
    {
        RecordingTick due = Due(1);
        var recordings = new HeldRecordings();

        await Round(
                Holding(due),
                recordings,
                new RecordingDriver(),
                programmes: Announcing(due, AudioMode.DualMono, 2))
            .RunAsync(CancellationToken.None);

        Assert.Equal(AudioMode.Undetermined, due.Snapshot.Audio);
        Assert.Equal(ProgrammeSnapshot.SoundsUnannounced, due.Snapshot.Sounds);

        Recording written = Assert.Single(recordings.Rows);

        Assert.Equal(AudioMode.DualMono, written.SnapshotAudio);
        Assert.Equal(2, written.SnapshotSounds);
    }

    [Fact]
    public async Task TheSoundTheReservationCarriesStandsWhenTheGuideNoLongerHoldsTheProgramme()
    {
        RecordingTick due = Due(1, audio: AudioMode.DualMono, sounds: 2);
        var recordings = new HeldRecordings();

        await Round(Holding(due), recordings, new RecordingDriver()).RunAsync(CancellationToken.None);

        Recording written = Assert.Single(recordings.Rows);

        Assert.Equal(AudioMode.DualMono, written.SnapshotAudio);
        Assert.Equal(2, written.SnapshotSounds);
    }

    [Fact]
    public async Task AnAnnouncementThatSaysNothingOfTheSoundLeavesTheReservationsWordStanding()
    {
        RecordingTick due = Due(1, audio: AudioMode.DualMono, sounds: 2);
        var recordings = new HeldRecordings();

        await Round(
                Holding(due),
                recordings,
                new RecordingDriver(),
                programmes: Announcing(due, AudioMode.Undetermined, ProgrammeSnapshot.SoundsUnannounced))
            .RunAsync(CancellationToken.None);

        Recording written = Assert.Single(recordings.Rows);

        Assert.Equal(AudioMode.DualMono, written.SnapshotAudio);
        Assert.Equal(2, written.SnapshotSounds);
    }

    [Fact]
    public async Task NothingElseInTheSnapshotIsReReadWhenTheRecordingStarts()
    {
        RecordingTick due = Due(1);
        var recordings = new HeldRecordings();

        await Round(
                Holding(due),
                recordings,
                new RecordingDriver(),
                programmes: Announcing(due, AudioMode.Stereo, 1))
            .RunAsync(CancellationToken.None);

        Recording written = Assert.Single(recordings.Rows);

        Assert.Equal(due.Snapshot.Name, written.SnapshotName);
        Assert.Equal(due.Snapshot.Summary, written.SnapshotSummary);
        Assert.Equal(due.Snapshot.Extended, written.SnapshotExtended);
        Assert.Equal(due.Snapshot.Genres, written.SnapshotGenres);
        Assert.Equal(due.Snapshot.CapturedAt, written.CapturedAt);
    }

    private static async Task<IReadOnlyList<OutcomeDetail>> Weighing(IReadOnlyList<Recording> running, long free)
    {
        var recordings = new HeldRecordings();
        recordings.Rows.AddRange(running);

        await Round(Holding(Due(1)), recordings, new RecordingDriver { FreeBytes = free })
            .RunAsync(CancellationToken.None);

        return recordings.Rows[^1].OutcomeDetail;
    }

    private static async Task<IReadOnlyList<Guid>> Instead(DateTime windowEnd)
    {
        var recordings = new HeldRecordings();
        recordings.Rows.Add(InFlight(Airs.AddMinutes(-30), windowEnd));

        var driver = new RecordingDriver
        {
            RefusesToStart = DriverCall<SessionSnapshot>.Refused(
                new DriverProblem(SessionRefusalTitles.NoDeviceFree, [])),
        };

        RecordingRun run = await Round(Holding(Due(1)), recordings, driver).RunAsync(CancellationToken.None);

        return Assert.Single(run.Refused).RecordedInstead;
    }

    private static async Task<IReadOnlyList<IReadOnlyList<OutcomeDetail>>> StartingTwo(long free)
    {
        var recordings = new HeldRecordings();

        await Round(Holding(Due(1), Due(2)), recordings, new RecordingDriver { FreeBytes = free })
            .RunAsync(CancellationToken.None);

        Assert.Equal(2, recordings.Rows.Count);

        return [.. recordings.Rows.Select(row => row.OutcomeDetail)];
    }

    private static async Task<IReadOnlyList<RecordingId>> Stopping(DateTime windowEnd)
    {
        var recordings = new HeldRecordings();
        recordings.Rows.Add(InFlight(Airs.AddMinutes(-30), windowEnd));

        RecordingRun run = await Round(Holding(), recordings, new RecordingDriver())
            .RunAsync(CancellationToken.None);

        return run.Stopped;
    }

    [Fact]
    public async Task ARecordingStartedLateIsPromisedTheWindowItsReservationAskedFor()
    {
        var recordings = new HeldRecordings();
        DateTime fiftyMinutesLate = Airs.AddMinutes(50);

        await Round(
                Holding(Due(1, until: Airs.AddMinutes(200))),
                recordings,
                new RecordingDriver(),
                at: fiftyMinutesLate)
            .RunAsync(CancellationToken.None);

        Recording written = Assert.Single(recordings.Rows);

        Assert.Equal(Airs + Head, written.ExpectedWindowStart);
        Assert.Equal(Airs.AddMinutes(200), written.ExpectedWindowEnd);
        Assert.Equal(fiftyMinutesLate, written.StartedAtActual);
    }

    [Fact]
    public async Task AReservationThatOpensPartWayThroughIsPromisedFromWhereItOpensRatherThanFromTheRound()
    {
        var recordings = new HeldRecordings();
        DateTime opens = Airs.AddMinutes(50);

        await Round(
                Holding(Due(1, from: opens, until: Airs.AddMinutes(200))),
                recordings,
                new RecordingDriver(),
                at: opens.AddSeconds(4))
            .RunAsync(CancellationToken.None);

        Recording written = Assert.Single(recordings.Rows);

        Assert.Equal(opens + Head, written.ExpectedWindowStart);
    }

    [Fact]
    public async Task WhatIsDueIsAskedForAsFarAheadAsTheRecorderPrepares()
    {
        PlannedReservations reservations = Holding(Due(1));

        await Round(reservations, new HeldRecordings(), new RecordingDriver()).RunAsync(CancellationToken.None);

        Assert.Equal(Settings.StartingAhead, Assert.Single(reservations.AskedAhead));
        Assert.Equal(TimeSpan.FromSeconds(10), Settings.StartingAhead);
    }

    [Fact]
    public async Task AReservationAboutToOpenIsStartedBeforeItsStartAndKeepsTheWindowItWasPromised()
    {
        var recordings = new HeldRecordings();
        var driver = new RecordingDriver();
        DateTime aheadOfIt = Airs.AddSeconds(-8);

        RecordingRun run = await Round(Holding(Due(1)), recordings, driver, at: aheadOfIt)
            .RunAsync(CancellationToken.None);

        Recording written = Assert.Single(recordings.Rows);

        Assert.Equal(written.Id, Assert.Single(run.Started));
        Assert.Single(driver.Started);
        Assert.Equal(aheadOfIt, written.StartedAtActual);
        Assert.Equal(Airs + Head, written.ExpectedWindowStart);
        Assert.Empty(run.HeldBack);
    }

    [Theory]
    [InlineData("noDeviceFree")]
    [InlineData("noLock")]
    [InlineData("draining")]
    public async Task ARefusalAheadOfTheStartGivesTheClaimBackAndWritesNothingDown(string title)
    {
        RecordingTick due = Due(1);
        PlannedReservations reservations = Holding(due);
        RefusalLedger ledger = new RefusalLedger().Knowing(due);
        var driver = new RecordingDriver
        {
            RefusesToStart = DriverCall<SessionSnapshot>.Refused(new DriverProblem(title, [])),
        };

        RecordingRun run = await Round(
                reservations,
                new HeldRecordings(),
                driver,
                at: Airs.AddSeconds(-5),
                ledger: ledger)
            .RunAsync(CancellationToken.None);

        Assert.Equal(due.Id, Assert.Single(run.HeldBack));
        Assert.Empty(run.Refused);
        Assert.Empty(run.Started);
        Assert.Equal(due.Id, Assert.Single(reservations.Released));
        Assert.Empty(ledger.Outcomes.Held);
        Assert.Empty(ledger.Tuning.Failures);
    }

    [Fact]
    public async Task TheSameRefusalOnceTheStartHasComeIsWrittenDown()
    {
        RecordingTick due = Due(1);
        RefusalLedger ledger = new RefusalLedger().Knowing(due);
        var driver = new RecordingDriver
        {
            RefusesToStart = DriverCall<SessionSnapshot>.Refused(
                new DriverProblem(SessionRefusalTitles.NoDeviceFree, [])),
        };

        RecordingRun run = await Round(Holding(due), new HeldRecordings(), driver, ledger: ledger)
            .RunAsync(CancellationToken.None);

        Assert.Empty(run.HeldBack);
        Assert.Equal(RecordingRefusalKind.TunerContended, Assert.Single(run.Refused).Kind);
        Assert.Single(ledger.Outcomes.Held);
    }

    [Fact]
    public async Task AChannelThatCannotBeTunedAheadOfTheStartIsLeftForTheStartToReport()
    {
        RecordingTick due = Due(1);
        PlannedReservations reservations = Holding(due);

        RecordingRun run = await Round(
                reservations,
                new HeldRecordings(),
                new RecordingDriver(),
                resolution: TuningResolution.Refused(TuningRefusal.NoSelectedChannel),
                at: Airs.AddSeconds(-5))
            .RunAsync(CancellationToken.None);

        Assert.Equal(due.Id, Assert.Single(run.HeldBack));
        Assert.Empty(run.Refused);
        Assert.Empty(reservations.Claimed);
    }

    [Fact]
    public async Task AStartThatThrowsAheadOfItsStartStopsTheSessionGivesTheClaimBackAndIsTriedAgain()
    {
        RecordingTick due = Due(1);
        PlannedReservations reservations = Holding(due);
        var recordings = new HeldRecordings
        {
            RefusingToAdd = new InvalidOperationException("the ledger would not take it"),
        };
        var driver = new RecordingDriver();

        RecordingRun run = await Round(reservations, recordings, driver, at: Airs.AddSeconds(-5))
            .RunAsync(CancellationToken.None);

        Assert.Equal(due.Id, Assert.Single(run.HeldBack));
        Assert.Empty(run.Refused);
        Assert.Equal(due.Id, Assert.Single(reservations.Released));
        Assert.Single(driver.Stopped);
    }

    [Fact]
    public async Task AGuideThatCannotBeReadLeavesTheRestOfTheRoundStanding()
    {
        var recordings = new HeldRecordings();
        ReservationId following = ReservationId.New();
        Recording over = InFlight(Airs.AddMinutes(-30), Airs);
        Recording running = InFlight(Airs.AddMinutes(-30), Airs.AddMinutes(30), reservationId: following);

        recordings.Rows.Add(over);
        recordings.Rows.Add(running);

        var driver = new RecordingDriver();
        RecordingRun run = await Round(
                Holding(Due(9, startedAt: Airs) with { Id = following }),
                recordings,
                driver,
                programmes: new UnreadableGuide())
            .RunAsync(CancellationToken.None);

        Assert.Equal(over.Id, Assert.Single(run.Stopped));
        Assert.Empty(run.Followed);
    }

    [Fact(DisplayName = "5.1: a recording goes to the disk in use with the most room, and its row names that disk")]
    public async Task ARecordingGoesToTheDiskInUseWithTheMostRoomAndItsRowNamesThatDisk()
    {
        HeldRecordings recordings = new();
        RecordingDriver driver = new() { Roots = [Room("primary", Plenty), Room(DiskA, Plenty / 9), Room(DiskB, Plenty / 2)] };

        await Round(Holding(Due(1)), recordings, driver, rows: TwoDisks(), status: DiskPlacing.ADriverThatChoosesDisks())
            .RunAsync(CancellationToken.None);

        Recording written = Assert.Single(recordings.Rows);

        Assert.Equal(DiskB, Assert.Single(driver.Started).OutputRoot);
        Assert.Equal(DiskB, written.OutputRoot.Value);
        Assert.Empty(written.OutcomeDetail);
    }

    [Fact(DisplayName = "5.1 and 5.3: two recordings starting in one round use one answer about the disks and go to two disks alike")]
    public async Task TwoRecordingsStartingInOneRoundUseOneAnswerAndGoToTwoDisksAlike()
    {
        HeldRecordings recordings = new();
        RecordingDriver driver = new() { Roots = [Room(DiskA, Plenty), Room(DiskB, Plenty)] };

        await Round(Holding(Due(1), Due(2)), recordings, driver, rows: TwoDisks()).RunAsync(CancellationToken.None);

        Assert.Equal([DiskA, DiskB], driver.Started.Select(asked => asked.OutputRoot));
        Assert.Equal([DiskA, DiskB], recordings.Rows.Select(row => row.OutputRoot.Value));
        Assert.Single(driver.Log, entry => entry == "storage");
    }

    [Theory(DisplayName = "6: a disk the driver refuses as unknown or unavailable is followed by the next disk in the same round, and the row and its precheck are those of the disk that took it")]
    [InlineData(SessionRefusalTitles.UnknownOutputRoot)]
    [InlineData(SessionRefusalTitles.OutputUnavailable)]
    public async Task ADiskTheDriverRefusesIsFollowedByTheNextInTheSameRound(string title)
    {
        RecordingTick due = Due(1);
        PlannedReservations reservations = Holding(due);
        HeldRecordings recordings = new();
        RefusalLedger ledger = new RefusalLedger().Knowing(due);
        RecordingDriver driver = new() { Roots = [Room(DiskA, Plenty), Room(DiskB, 1)] };
        driver.RefusesToStartOn[DiskA] = TheDriverSaid(title);

        RecordingRun run = await Round(reservations, recordings, driver, ledger: ledger, rows: TwoDisks())
            .RunAsync(CancellationToken.None);

        Recording written = Assert.Single(recordings.Rows);

        Assert.Equal([DiskA, DiskB], driver.Started.Select(asked => asked.OutputRoot));
        Assert.Single(driver.Started.Select(asked => asked.SessionId).Distinct());
        Assert.Single(driver.Started.Select(asked => asked.RecordingId).Distinct());
        Assert.Equal(DiskB, written.OutputRoot.Value);
        Assert.Equal([RecordingFault.RefusedByDiskPrecheck], written.OutcomeDetail.Select(detail => detail.Fault));
        Assert.Equal(written.Id, Assert.Single(run.Started));
        Assert.Empty(run.Refused);
        Assert.Empty(reservations.Released);
        Assert.Empty(driver.Stopped);
        Assert.Empty(ledger.Outcomes.Held);
    }

    [Theory(DisplayName = "6: a refusal that is not about the disk is not followed by another disk")]
    [InlineData(SessionRefusalTitles.NoDeviceFree, RecordingRefusalKind.TunerContended)]
    [InlineData(SessionRefusalTitles.NoLock, RecordingRefusalKind.DriverRefused)]
    [InlineData(SessionRefusalTitles.DiskFull, RecordingRefusalKind.DriverRefused)]
    public async Task ARefusalThatIsNotAboutTheDiskIsNotFollowedByAnotherDisk(string title, RecordingRefusalKind kind)
    {
        RecordingDriver driver = new() { Roots = [Room(DiskA, Plenty), Room(DiskB, Plenty / 2)] };
        driver.RefusesToStartOn[DiskA] = TheDriverSaid(title);

        RecordingRun run = await Round(Holding(Due(1)), new HeldRecordings(), driver, rows: TwoDisks())
            .RunAsync(CancellationToken.None);

        Assert.Equal(DiskA, Assert.Single(driver.Started).OutputRoot);
        RecordingRefusal refusal = Assert.Single(run.Refused);

        Assert.Equal(kind, refusal.Kind);
        Assert.Null(refusal.Disk);
    }

    [Fact(DisplayName = "6: after a start the driver did not answer, no other disk is tried in that round, and a driver that holds no such session gets the claim back")]
    public async Task AfterAStartTheDriverDidNotAnswerNoOtherDiskIsTriedInThatRound()
    {
        RecordingTick due = Due(1);
        PlannedReservations reservations = Holding(due);
        HeldRecordings recordings = new();
        RecordingDriver driver = new() { Roots = [Room(DiskA, Plenty), Room(DiskB, Plenty / 2)], HoldsWhatItStarted = false };
        driver.RefusesToStartOn[DiskA] = DriverCall<SessionSnapshot>.Unreachable("the answer never came");

        RecordingRun run = await Round(reservations, recordings, driver, rows: TwoDisks()).RunAsync(CancellationToken.None);

        Assert.Equal(DiskA, Assert.Single(driver.Started).OutputRoot);
        Assert.Single(driver.Asked);
        Assert.Empty(recordings.Rows);
        Assert.Equal(due.Id, Assert.Single(reservations.Released));
        Assert.Equal(RecordingRefusalKind.DriverUnreachable, Assert.Single(run.Refused).Kind);
    }

    [Fact(DisplayName = "the same start reaching the driver though its answer was lost is written down once, on the disk it was asked for")]
    public async Task AStartWhoseAnswerWasLostIsWrittenDownOnceOnTheDiskItWasAskedFor()
    {
        HeldRecordings recordings = new();
        RecordingDriver driver = new() { Roots = [Room(DiskA, Plenty), Room(DiskB, Plenty / 2)], HoldsWhatItStarted = true };
        driver.RefusesToStartOn[DiskA] = DriverCall<SessionSnapshot>.Unreachable("the answer never came");

        await Round(Holding(Due(1)), recordings, driver, rows: TwoDisks()).RunAsync(CancellationToken.None);

        Assert.Equal(DiskA, Assert.Single(driver.Started).OutputRoot);
        Assert.Equal(DiskA, Assert.Single(recordings.Rows).OutputRoot.Value);
    }

    [Fact(DisplayName = "6: when no disk in use takes the start, nothing is written, the claim is given back, the refusal is not a final one, and the next tick tries every disk again")]
    public async Task WhenNoDiskTakesTheStartTheNextTickTriesAgain()
    {
        RecordingTick due = Due(1);
        PlannedReservations reservations = Holding(due);
        HeldRecordings recordings = new();
        RefusalLedger ledger = new RefusalLedger().Knowing(due);
        RecordingDriver driver = new() { Roots = [Room(DiskA, Plenty), Room(DiskB, Plenty / 2)] };
        driver.RefusesToStartOn[DiskA] = TheDriverSaid(SessionRefusalTitles.OutputUnavailable);
        driver.RefusesToStartOn[DiskB] = TheDriverSaid(SessionRefusalTitles.OutputUnavailable);
        DiskPrecheckService placing = DiskPlacing.Service(driver, new HeldMoment(Airs));

        RecordingRun refused = await Round(reservations, recordings, driver, ledger: ledger, rows: TwoDisks(), placing: placing)
            .RunAsync(CancellationToken.None);

        RecordingRefusal refusal = Assert.Single(refused.Refused);

        Assert.Equal([DiskA, DiskB], driver.Started.Select(asked => asked.OutputRoot));
        Assert.Equal(RecordingRefusalKind.DriverRefused, refusal.Kind);
        Assert.Equal(DiskPassedOver.NotWritable, refusal.Disk);
        Assert.Equal(SessionRefusalTitles.OutputUnavailable, refusal.Note);
        Assert.Null(refusal.Reported);
        Assert.Empty(recordings.Rows);
        Assert.Equal(due.Id, Assert.Single(reservations.Released));
        Assert.Empty(driver.Stopped);
        Assert.Empty(ledger.Outcomes.Held);

        driver.RefusesToStartOn.Remove(DiskB);

        RecordingRun started = await Round(
                reservations,
                recordings,
                driver,
                at: Airs.AddSeconds(5),
                ledger: ledger,
                rows: TwoDisks(),
                placing: placing)
            .RunAsync(CancellationToken.None);

        Assert.Equal([DiskA, DiskB, DiskA, DiskB], driver.Started.Select(asked => asked.OutputRoot));
        Assert.Equal(DiskB, Assert.Single(recordings.Rows).OutputRoot.Value);
        Assert.Single(started.Started);
        Assert.Empty(ledger.Outcomes.Held);
    }

    [Theory(DisplayName = "a recording fixed to a disk this process does not see is started on another disk in use and says the fixed one was not found, and is started on it only when no disk in use is seen")]
    [InlineData(false, DiskB, RecordingFault.FixedDiskNotFound)]
    [InlineData(true, DiskA, null)]
    public async Task ARecordingIsNotStartedOnADiskThisProcessDoesNotSee(bool everyDiskHidden, string on, RecordingFault? said)
    {
        HeldRecordings recordings = new();
        RecordingDriver driver = new()
        {
            Roots =
            [
                DiskPlacing.Room(DiskA, Plenty, folder: "shelf-a"),
                DiskPlacing.Room(DiskB, Plenty / 2, folder: "shelf-b"),
            ],
        };
        HeldDiskFolderSight sight = new();
        sight.Hidden.UnionWith(everyDiskHidden ? ["shelf-a", "shelf-b"] : ["shelf-a"]);
        DiskPrecheckService placing = DiskPlacing.Service(driver, new HeldMoment(Airs), sight: sight);
        RecordingDisk[] rows =
        [
            Switched("primary", on: false),
            Switched(DiskA, isFixed: true).SeenIn(new DiskFolder("shelf-a"), Airs.AddDays(-1)),
            Switched(DiskB).SeenIn(new DiskFolder("shelf-b"), Airs.AddDays(-1)),
        ];

        await Round(Holding(Due(1)), recordings, driver, rows: rows, placing: placing).RunAsync(CancellationToken.None);

        Recording written = Assert.Single(recordings.Rows);

        Assert.Equal(on, Assert.Single(driver.Started).OutputRoot);
        Assert.Equal(on, written.OutputRoot.Value);
        Assert.Equal(said, written.OutcomeDetail.SingleOrDefault()?.Fault);
    }

    [Fact(DisplayName = "6: a disk the driver refused goes last the next time the reservation is tried, until the reservation has started")]
    public async Task ADiskTheDriverRefusedGoesLastTheNextTimeTheReservationIsTried()
    {
        RecordingTick due = Due(1);
        PlannedReservations reservations = Holding(due);
        HeldRecordings recordings = new();
        RecordingDriver driver = new() { Roots = [Room(DiskA, Plenty), Room(DiskB, Plenty / 2)] };
        driver.RefusesToStartOn[DiskA] = TheDriverSaid(SessionRefusalTitles.OutputUnavailable);
        driver.RefusesToStartOn[DiskB] = TheDriverSaid(SessionRefusalTitles.NoDeviceFree);
        DiskPrecheckService placing = DiskPlacing.Service(driver, new HeldMoment(Airs));

        await Round(reservations, recordings, driver, rows: TwoDisks(), placing: placing).RunAsync(CancellationToken.None);

        driver.RefusesToStartOn.Clear();

        await Round(reservations, recordings, driver, at: Airs.AddSeconds(5), rows: TwoDisks(), placing: placing)
            .RunAsync(CancellationToken.None);

        Assert.Equal([DiskA, DiskB, DiskB], driver.Started.Select(asked => asked.OutputRoot));
        Assert.Equal(DiskB, Assert.Single(recordings.Rows).OutputRoot.Value);

        RecordingTick next = Due(2);

        await Round(Holding(next), recordings, driver, at: Airs.AddSeconds(10), rows: TwoDisks(), placing: placing)
            .RunAsync(CancellationToken.None);

        Assert.Equal(DiskA, driver.Started[^1].OutputRoot);
    }

    [Fact(DisplayName = "6: a disk on which the driver did not answer the start goes last the next time the reservation is tried, so the next tick starts on another disk")]
    public async Task ADiskOnWhichTheDriverDidNotAnswerTheStartGoesLastTheNextTime()
    {
        RecordingTick due = Due(1);
        PlannedReservations reservations = Holding(due);
        HeldRecordings recordings = new();
        RecordingDriver driver = new() { Roots = [Room(DiskA, Plenty), Room(DiskB, Plenty / 2)], HoldsWhatItStarted = false };
        driver.RefusesToStartOn[DiskA] = DriverCall<SessionSnapshot>.Unreachable("the answer never came");
        DiskPrecheckService placing = DiskPlacing.Service(driver, new HeldMoment(Airs));

        await Round(reservations, recordings, driver, rows: TwoDisks(), placing: placing).RunAsync(CancellationToken.None);

        Assert.Equal(DiskA, Assert.Single(driver.Started).OutputRoot);
        Assert.Empty(recordings.Rows);

        RecordingRun next = await Round(reservations, recordings, driver, at: Airs.AddSeconds(5), rows: TwoDisks(), placing: placing)
            .RunAsync(CancellationToken.None);

        Assert.Equal([DiskA, DiskB], driver.Started.Select(asked => asked.OutputRoot));
        Assert.Equal(DiskB, Assert.Single(recordings.Rows).OutputRoot.Value);
        Assert.Single(next.Started);

        await Round(Holding(Due(2)), recordings, driver, at: Airs.AddSeconds(10), rows: TwoDisks(), placing: placing)
            .RunAsync(CancellationToken.None);

        Assert.Equal(DiskA, driver.Started[^1].OutputRoot);
    }

    [Fact(DisplayName = "a process that stopped right after a start the driver did not answer remembers nothing and asks the same disk first again")]
    public async Task AProcessThatStoppedAfterAStartTheDriverDidNotAnswerAsksTheSameDiskFirstAgain()
    {
        PlannedReservations reservations = Holding(Due(1));
        HeldRecordings recordings = new();
        RecordingDriver driver = new() { Roots = [Room(DiskA, Plenty), Room(DiskB, Plenty / 2)], HoldsWhatItStarted = false };
        driver.RefusesToStartOn[DiskA] = DriverCall<SessionSnapshot>.Unreachable("the answer never came");

        await Round(reservations, recordings, driver, rows: TwoDisks()).RunAsync(CancellationToken.None);
        await Round(reservations, recordings, driver, at: Airs.AddSeconds(5), rows: TwoDisks()).RunAsync(CancellationToken.None);

        Assert.Equal([DiskA, DiskA], driver.Started.Select(asked => asked.OutputRoot));
        Assert.Empty(recordings.Rows);
    }

    [Fact(DisplayName = "a process that stopped right after a disk refused remembers nothing, asks that disk again, and still ends on the next one")]
    public async Task AProcessThatStoppedAfterARefusalAsksTheDiskAgainAndStillEndsOnTheNextOne()
    {
        RecordingTick due = Due(1);
        PlannedReservations reservations = Holding(due);
        HeldRecordings recordings = new();
        RecordingDriver driver = new() { Roots = [Room(DiskA, Plenty), Room(DiskB, Plenty / 2)] };
        driver.RefusesToStartOn[DiskA] = TheDriverSaid(SessionRefusalTitles.OutputUnavailable);
        driver.RefusesToStartOn[DiskB] = TheDriverSaid(SessionRefusalTitles.NoDeviceFree);

        await Round(reservations, recordings, driver, rows: TwoDisks()).RunAsync(CancellationToken.None);

        driver.RefusesToStartOn.Remove(DiskB);

        await Round(reservations, recordings, driver, at: Airs.AddSeconds(5), rows: TwoDisks()).RunAsync(CancellationToken.None);

        Assert.Equal([DiskA, DiskB, DiskA, DiskB], driver.Started.Select(asked => asked.OutputRoot));
        Assert.Equal(DiskB, Assert.Single(recordings.Rows).OutputRoot.Value);
    }

    [Fact(DisplayName = "a ledger that will not take the row after the second disk took the start stops that one session and gives the claim back")]
    public async Task ALedgerThatWillNotTakeTheRowAfterTheSecondDiskTookTheStartStopsTheSession()
    {
        RecordingTick due = Due(1);
        PlannedReservations reservations = Holding(due);
        HeldRecordings recordings = new() { RefusingToAdd = new InvalidOperationException("the ledger would not take it") };
        RecordingDriver driver = new() { Roots = [Room(DiskA, Plenty), Room(DiskB, Plenty / 2)] };
        driver.RefusesToStartOn[DiskA] = TheDriverSaid(SessionRefusalTitles.OutputUnavailable);

        RecordingRun run = await Round(reservations, recordings, driver, rows: TwoDisks()).RunAsync(CancellationToken.None);

        Assert.Equal(2, driver.Started.Count);
        Assert.Equal(driver.Started[1].SessionId, Assert.Single(driver.Stopped));
        Assert.Equal(due.Id, Assert.Single(reservations.Released));
        Assert.Equal(RecordingRefusalKind.StartAbandoned, Assert.Single(run.Refused).Kind);
    }

    [Fact(DisplayName = "6: with every disk switched off, the configured root included, nothing is asked of the driver and the reservation stays to be tried")]
    public async Task WithEveryDiskSwitchedOffNothingIsAskedOfTheDriver()
    {
        RecordingTick due = Due(1);
        PlannedReservations reservations = Holding(due);
        HeldRecordings recordings = new();
        RecordingDriver driver = new();

        RecordingRun run = await Round(reservations, recordings, driver, rows: [Switched("primary", on: false)])
            .RunAsync(CancellationToken.None);

        RecordingRefusal refusal = Assert.Single(run.Refused);

        Assert.Empty(driver.Started);
        Assert.Empty(driver.Stopped);
        Assert.Empty(recordings.Rows);
        Assert.Equal(due.Id, Assert.Single(reservations.Released));
        Assert.Equal(RecordingRefusalKind.NoDiskInUse, refusal.Kind);
        Assert.Null(refusal.Reported);
    }

    [Fact(DisplayName = "6: a driver from before disks were chosen records to the configured root whatever the switches and the fixed disk say, and a refusal of that root is not followed by another disk")]
    public async Task AnOlderDriverRecordsToTheConfiguredRootWhateverTheSwitchesSay()
    {
        HeldRecordings recordings = new();
        RecordingDriver driver = new() { Roots = [Room("primary", 1), Room(DiskA, Plenty)] };
        RecordingDisk[] rows = [Switched("primary", on: false), Switched(DiskA, isFixed: true)];

        await Round(
                Holding(Due(1)),
                recordings,
                driver,
                rows: rows,
                status: DiskPlacing.ADriverFromBeforeDisksWereChosen())
            .RunAsync(CancellationToken.None);

        Recording written = Assert.Single(recordings.Rows);

        Assert.Equal("primary", Assert.Single(driver.Started).OutputRoot);
        Assert.Equal("primary", written.OutputRoot.Value);
        Assert.Equal([RecordingFault.RefusedByDiskPrecheck], written.OutcomeDetail.Select(detail => detail.Fault));

        RecordingDriver refusing = new() { RefusesToStart = TheDriverSaid(SessionRefusalTitles.UnknownOutputRoot) };

        RecordingRun run = await Round(
                Holding(Due(2)),
                new HeldRecordings(),
                refusing,
                rows: rows,
                status: DiskPlacing.ADriverFromBeforeDisksWereChosen())
            .RunAsync(CancellationToken.None);

        Assert.Equal("primary", Assert.Single(refusing.Started).OutputRoot);
        Assert.Equal(DiskPassedOver.NotFound, Assert.Single(run.Refused).Disk);
    }

    [Fact(DisplayName = "5.2: a fixed disk with room for the programme is recorded on though another has more room, and nothing is noted")]
    public async Task AFixedDiskWithRoomIsRecordedOnThoughAnotherHasMoreRoom()
    {
        HeldRecordings recordings = new();
        RecordingDriver driver = new() { Roots = [Room(DiskA, Plenty / 9), Room(DiskB, Plenty)] };
        WrittenLines log = new();

        await Round(Holding(Due(1)), recordings, driver, log: log, rows: TwoDisks(fixedTo: DiskA))
            .RunAsync(CancellationToken.None);

        Recording written = Assert.Single(recordings.Rows);

        Assert.Equal(DiskA, written.OutputRoot.Value);
        Assert.Empty(written.OutcomeDetail);
        Assert.Empty(log.Saying("and not on the fixed disk"));
    }

    [Fact(DisplayName = "5.2: a fixed disk that could not be measured is passed over, the recording goes to another disk, its row keeps that the fixed disk was not used, and the log says why")]
    public async Task AFixedDiskThatCouldNotBeMeasuredIsPassedOverAndTheLogSaysWhy()
    {
        HeldRecordings recordings = new();
        RecordingDriver driver = new() { Roots = [Room(DiskA, 0, total: 0), Room(DiskB, Plenty)] };
        WrittenLines log = new();

        await Round(Holding(Due(1)), recordings, driver, log: log, rows: TwoDisks(fixedTo: DiskA))
            .RunAsync(CancellationToken.None);

        Recording written = Assert.Single(recordings.Rows);
        OutcomeDetail noted = Assert.Single(written.OutcomeDetail);

        Assert.Equal(DiskB, Assert.Single(driver.Started).OutputRoot);
        Assert.Equal(DiskB, written.OutputRoot.Value);
        Assert.Equal(RecordingFault.FixedDiskUnmeasured, noted.Fault);
        Assert.Equal(string.Empty, noted.Note);
        Assert.Equal(Airs, noted.NoticedAt);
        Assert.Null(written.Outcome);

        WrittenLine told = Assert.Single(log.Saying("and not on the fixed disk"));

        Assert.Equal(LogLevel.Warning, told.Level);
        Assert.Equal(DiskB, told.Value("Disk"));
        Assert.Equal(DiskA, told.Value("Fixed"));
        Assert.Equal(DiskPassedOver.Unmeasured, told.Value("Reason"));
    }

    [Fact(DisplayName = "5.2: a fixed disk the driver does not name, and one with too little room while another has enough, each leave their own fault on the row")]
    public async Task AFixedDiskNotNamedAndOneShortOfRoomEachLeaveTheirOwnFault()
    {
        HeldRecordings away = new();
        HeldRecordings small = new();

        await Round(Holding(Due(1)), away, new RecordingDriver { Roots = [Room(DiskB, Plenty)] }, rows: TwoDisks(fixedTo: DiskA))
            .RunAsync(CancellationToken.None);
        await Round(Holding(Due(2)), small, new RecordingDriver { Roots = [Room(DiskA, 1), Room(DiskB, Plenty)] }, rows: TwoDisks(fixedTo: DiskA))
            .RunAsync(CancellationToken.None);

        Assert.Equal(
            [(DiskB, RecordingFault.FixedDiskNotFound)],
            away.Rows.Select(written => (written.OutputRoot.Value, Assert.Single(written.OutcomeDetail).Fault)));
        Assert.Equal(
            [(DiskB, RecordingFault.FixedDiskShortOfRoom)],
            small.Rows.Select(written => (written.OutputRoot.Value, Assert.Single(written.OutcomeDetail).Fault)));
    }

    [Fact(DisplayName = "5.2: a fixed disk the driver refuses is followed by another disk, the row keeps that the fixed disk was not used, and the log says it could not be written to")]
    public async Task AFixedDiskTheDriverRefusesIsFollowedByAnotherAndTheLogSaysWhy()
    {
        HeldRecordings recordings = new();
        RecordingDriver driver = new() { Roots = [Room(DiskA, Plenty), Room(DiskB, Plenty)] };
        driver.RefusesToStartOn[DiskA] = TheDriverSaid(SessionRefusalTitles.OutputUnavailable);
        WrittenLines log = new();

        await Round(Holding(Due(1)), recordings, driver, log: log, rows: TwoDisks(fixedTo: DiskA))
            .RunAsync(CancellationToken.None);

        Recording written = Assert.Single(recordings.Rows);
        OutcomeDetail noted = Assert.Single(written.OutcomeDetail);

        Assert.Equal(DiskB, written.OutputRoot.Value);
        Assert.Equal(RecordingFault.FixedDiskNotWritable, noted.Fault);
        Assert.Equal(string.Empty, noted.Note);
        Assert.Equal(DiskPassedOver.NotWritable, Assert.Single(log.Saying("and not on the fixed disk")).Value("Reason"));
    }

    [Fact(DisplayName = "5.2: a fixed disk on which the driver did not answer the start is passed over the next time, and the row and the log say the start there was not answered, not that the disk could not be written to")]
    public async Task AFixedDiskOnWhichTheDriverDidNotAnswerTheStartIsPassedOverTheNextTime()
    {
        PlannedReservations reservations = Holding(Due(1));
        HeldRecordings recordings = new();
        RecordingDriver driver = new() { Roots = [Room(DiskA, Plenty), Room(DiskB, Plenty)], HoldsWhatItStarted = false };
        driver.RefusesToStartOn[DiskA] = DriverCall<SessionSnapshot>.Unreachable("the answer never came");
        DiskPrecheckService placing = DiskPlacing.Service(driver, new HeldMoment(Airs));
        WrittenLines log = new();

        await Round(reservations, recordings, driver, rows: TwoDisks(fixedTo: DiskA), placing: placing)
            .RunAsync(CancellationToken.None);
        await Round(reservations, recordings, driver, at: Airs.AddSeconds(5), log: log, rows: TwoDisks(fixedTo: DiskA), placing: placing)
            .RunAsync(CancellationToken.None);

        Recording written = Assert.Single(recordings.Rows);

        Assert.Equal([DiskA, DiskB], driver.Started.Select(asked => asked.OutputRoot));
        Assert.Equal(DiskB, written.OutputRoot.Value);
        Assert.Equal(RecordingFault.FixedDiskStartUnanswered, Assert.Single(written.OutcomeDetail).Fault);
        Assert.Equal(DiskPassedOver.StartUnanswered, Assert.Single(log.Saying("and not on the fixed disk")).Value("Reason"));
    }

    [Fact(DisplayName = "5.2: a fixed disk too small for the programme is still recorded on when it is the only disk in use, with the usual note of the precheck and nothing about the fixed disk")]
    public async Task AFixedDiskTooSmallIsStillRecordedOnWhenItIsTheOnlyDiskInUse()
    {
        HeldRecordings recordings = new();
        RecordingDriver driver = new() { Roots = [Room(DiskA, 1)] };
        RecordingDisk[] rows = [Switched("primary", on: false), Switched(DiskA, isFixed: true)];

        await Round(Holding(Due(1)), recordings, driver, rows: rows).RunAsync(CancellationToken.None);

        Recording written = Assert.Single(recordings.Rows);

        Assert.Equal(DiskA, written.OutputRoot.Value);
        Assert.Equal([RecordingFault.RefusedByDiskPrecheck], written.OutcomeDetail.Select(detail => detail.Fault));
    }

    [Fact(DisplayName = "6: while the driver gives no answer about its disks a recording still starts, on the configured root when nothing was ever measured, and its row says the disk was not confirmed, not that it was short of room")]
    public async Task WhileTheDriverGivesNoAnswerAboutItsDisksARecordingStillStarts()
    {
        HeldRecordings recordings = new();
        RecordingDriver driver = new()
        {
            StorageSays = DriverCall<IReadOnlyList<StorageRootDto>>.Unreachable("the socket was not there"),
        };
        RecordingDisk[] rows = [Switched(DiskA)];

        await Round(Holding(Due(1)), recordings, driver, rows: rows).RunAsync(CancellationToken.None);

        Recording written = Assert.Single(recordings.Rows);

        Assert.Equal("primary", written.OutputRoot.Value);
        Assert.Equal([RecordingFault.UnconfirmedByDiskPrecheck], written.OutcomeDetail.Select(detail => detail.Fault));
    }

    [Fact(DisplayName = "a recording weighs only on the disk it is kept on when the next one is placed")]
    public async Task ARunningRecordingWeighsOnlyOnTheDiskItIsKeptOn()
    {
        HeldRecordings recordings = new();
        recordings.Rows.Add(InFlight(Airs.AddMinutes(-5), Airs.AddHours(2)));
        RecordingDriver driver = new() { Roots = [Room("primary", 2 * RoomForTheOneStarting), Room(DiskA, RoomForTheOneStarting)] };

        await Round(Holding(Due(1)), recordings, driver, rows: [Switched(DiskA)]).RunAsync(CancellationToken.None);

        Recording written = recordings.Rows[^1];

        Assert.Equal(DiskA, written.OutputRoot.Value);
        Assert.Empty(written.OutcomeDetail);
    }

    [Fact(DisplayName = "6: a retried start that no disk takes spends none of the attempts, writes no line of its own, and is tried again on the next tick")]
    public async Task ARetriedStartThatNoDiskTakesSpendsNoAttempt()
    {
        Scene scene = new(Due(1));
        scene.FailedEarlier(TuneFailureKind.NoData, Airs);
        scene.Driver.RefusesToStart = TheDriverSaid(SessionRefusalTitles.OutputUnavailable);

        RecordingRun first = await scene.TickAsync(Airs.AddMinutes(1));
        RecordingRun second = await scene.TickAsync(Airs.AddMinutes(1).AddSeconds(5));

        Assert.Equal(2, scene.Driver.Started.Count);
        Assert.Equal(DiskPassedOver.NotWritable, Assert.Single(first.Refused).Disk);
        Assert.Equal(DiskPassedOver.NotWritable, Assert.Single(second.Refused).Disk);
        Assert.Empty(first.Retried);
        Assert.Empty(second.GaveUp);
        Assert.Empty(scene.Lines(ReservationOutcomeKind.Retried));
        Assert.Empty(scene.Lines(ReservationOutcomeKind.GaveUpRetrying));

        scene.Driver.RefusesToStart = null;

        RecordingRun third = await scene.TickAsync(Airs.AddMinutes(1).AddSeconds(10));

        Assert.Single(third.Started);
        Assert.Equal(RetryResult.Started, Assert.Single(scene.Lines(ReservationOutcomeKind.Retried)).RetryResult);
    }

    [Fact(DisplayName = "6: retrying is given up for want of room only when every disk in use was measured and every one is short")]
    public async Task RetryingIsGivenUpForWantOfRoomOnlyWhenEveryDiskInUseIsMeasuredAndShort()
    {
        Scene everyDiskShort = new(Due(1));
        everyDiskShort.Ledger.Disks.Hold(TwoDisks());
        everyDiskShort.Driver.Roots = [Room(DiskA, 1), Room(DiskB, 0)];
        everyDiskShort.FailedEarlier(TuneFailureKind.NoData, Airs);

        RecordingRun gaveUp = await everyDiskShort.TickAsync(Airs.AddMinutes(2));

        Assert.Equal([everyDiskShort.Due.Id], gaveUp.GaveUp);
        Assert.Equal(
            RetryGiveUp.PrecheckFailed,
            Assert.Single(everyDiskShort.Lines(ReservationOutcomeKind.GaveUpRetrying)).GaveUpBecause);
        Assert.Empty(everyDiskShort.Driver.Started);

        Scene oneDiskUnmeasured = new(Due(2));
        oneDiskUnmeasured.Ledger.Disks.Hold(TwoDisks());
        oneDiskUnmeasured.Driver.Roots = [Room(DiskA, 1), Room(DiskB, 0, total: 0)];
        oneDiskUnmeasured.FailedEarlier(TuneFailureKind.NoData, Airs);

        RecordingRun retried = await oneDiskUnmeasured.TickAsync(Airs.AddMinutes(2));

        Assert.Empty(retried.GaveUp);
        Assert.Empty(oneDiskUnmeasured.Lines(ReservationOutcomeKind.GaveUpRetrying));
        Assert.Equal(DiskA, Assert.Single(oneDiskUnmeasured.Recordings.Rows).OutputRoot.Value);
    }

    [Theory(DisplayName = "6: a disk that cannot be measured, is not named or cannot be written to no longer ends the retries as a disk without room did")]
    [InlineData(0L, 0L, true, true)]
    [InlineData(4_000_000_000_000L, 8_000_000_000_000L, false, true)]
    [InlineData(4_000_000_000_000L, 8_000_000_000_000L, true, false)]
    public async Task ADiskThatCannotBeMeasuredOrWrittenToNoLongerEndsTheRetries(long free, long total, bool writable, bool named)
    {
        Scene scene = new(Due(1));
        scene.Driver.Roots = [Room(named ? "primary" : "another", free, total, writable)];
        scene.FailedEarlier(TuneFailureKind.NoData, Airs);

        RecordingRun run = await scene.TickAsync(Airs.AddMinutes(2));

        Assert.Empty(run.GaveUp);
        Assert.Single(run.Started);
        Assert.Empty(scene.Lines(ReservationOutcomeKind.GaveUpRetrying));
    }

    private static DriverCall<SessionSnapshot> TheDriverSaid(string title)
        => DriverCall<SessionSnapshot>.Refused(new DriverProblem(title, []));

    private static StorageRootDto Room(string name, long free, long total = 8_000_000_000_000L, bool writable = true)
        => DiskPlacing.Room(name, free, total, writable);

    private static RecordingDisk Switched(string name, bool on = true, bool isFixed = false)
        => RecordingDisk.Rehydrate(new OutputRoot(name), null, on, isFixed, Airs.AddDays(-1));

    private static RecordingDisk[] TwoDisks(string? fixedTo = null)
        =>
        [
            Switched("primary", on: false),
            Switched(DiskA, isFixed: fixedTo == DiskA),
            Switched(DiskB, isFixed: fixedTo == DiskB),
        ];

    private static PlannedReservations Holding(params RecordingTick[] ticks)
        => new PlannedReservations().Holding(ticks);

    private static RecordingRound Round(
        PlannedReservations reservations,
        HeldRecordings recordings,
        RecordingDriver driver,
        TuningResolution? resolution = null,
        DateTime? at = null,
        RefusalLedger? ledger = null,
        IAnnouncedProgrammes? programmes = null,
        WrittenLines? log = null,
        TroublesAlreadyTold? told = null,
        RecordingDisk[]? rows = null,
        HeldDriverObservation? status = null,
        DiskPrecheckService? placing = null)
    {
        var clock = new HeldMoment(at ?? Airs);
        IAnnouncedProgrammes held = programmes ?? new HeldProgrammes();
        RefusalLedger kept = ledger ?? new RefusalLedger { Log = log };
        DiskPrecheckService disks = placing ?? DiskPlacing.Service(driver, clock, status);

        kept.Disks.Hold(rows ?? []);

        return new RecordingRound(
            reservations,
            recordings,
            held,
            new ResolvedTuning(resolution ?? Terrestrial),
            kept.Disks,
            disks,
            driver,
            new ProgramExtensionFollower(
                recordings,
                held,
                driver,
                new EndsAlreadyAsked(),
                Settings,
                log?.For<ProgramExtensionFollower>() ?? NullLogger<ProgramExtensionFollower>.Instance),
            kept.Reporter,
            kept.Retries(held, disks, Settings),
            Settings,
            clock,
            told ?? new TroublesAlreadyTold(),
            log?.For<RecordingRound>() ?? NullLogger<RecordingRound>.Instance);
    }

    [Fact(DisplayName = "a start that did not lock is started again once the pause has passed, while the programme is on")]
    public async Task AStartThatDidNotLockIsStartedAgainOnceThePauseHasPassedWhileTheProgrammeIsOn()
    {
        var scene = new Scene(Due(1));
        scene.Driver.RefusesToStart = WouldNotLock;

        await scene.TickAsync(Airs);

        scene.Driver.RefusesToStart = null;

        RecordingRun run = await scene.TickAsync(Airs + Policy.BetweenAttempts);

        Recording written = Assert.Single(scene.Recordings.Rows);
        ReservationOutcome retried = Assert.Single(scene.Lines(ReservationOutcomeKind.Retried));

        Assert.Equal(written.Id, Assert.Single(run.Started));
        Assert.Equal([scene.Due.Id], run.Retried);
        Assert.Equal(2, scene.Driver.Started.Count);
        Assert.Equal(scene.Due.Id, written.ReservationId);
        Assert.Equal(RetryResult.Started, retried.RetryResult);
        Assert.Empty(retried.Faults);
        Assert.Equal(Airs + Policy.BetweenAttempts, retried.OccurredAt);
        Assert.Single(scene.Lines(ReservationOutcomeKind.TuneFailure));
        Assert.Empty(scene.Lines(ReservationOutcomeKind.GaveUpRetrying));
    }

    [Fact(DisplayName = "nothing is started again before the pause, and no claim is taken while waiting")]
    public async Task NothingIsStartedAgainBeforeThePauseAndNoClaimIsTakenWhileWaiting()
    {
        var scene = new Scene(Due(1));
        scene.Driver.RefusesToStart = WouldNotLock;

        await scene.TickAsync(Airs);

        scene.Driver.RefusesToStart = null;

        RecordingRun run = await scene.TickAsync(Airs + Policy.BetweenAttempts - TimeSpan.FromTicks(1));

        Assert.Empty(run.Started);
        Assert.Empty(run.Retried);
        Assert.Empty(run.GaveUp);
        Assert.Single(scene.Driver.Started);
        Assert.Single(scene.Reservations.Claimed);
        Assert.Empty(scene.Lines(ReservationOutcomeKind.Retried));
    }

    [Fact(DisplayName = "each attempt refused again is written down with its class, and the ceiling holds")]
    public async Task EachAttemptRefusedAgainIsWrittenDownWithItsClassAndTheCeilingHolds()
    {
        var scene = new Scene(Due(1));
        scene.Driver.RefusesToStart = WouldNotLock;

        await scene.TickAsync(Airs);
        await scene.TickAsync(Airs.AddMinutes(1));
        await scene.TickAsync(Airs.AddMinutes(2));

        RecordingRun spent = await scene.TickAsync(Airs.AddMinutes(3));
        RecordingRun after = await scene.TickAsync(Airs.AddMinutes(4));

        ReservationOutcome[] retried = [.. scene.Lines(ReservationOutcomeKind.Retried).OrderBy(line => line.OccurredAt)];
        ReservationOutcome gaveUp = Assert.Single(scene.Lines(ReservationOutcomeKind.GaveUpRetrying));

        Assert.Equal(3, scene.Driver.Started.Count);
        Assert.Equal(3, scene.Ledger.Tuning.Failures.Count);
        Assert.Equal([Airs.AddMinutes(1), Airs.AddMinutes(2)], retried.Select(line => line.OccurredAt));
        Assert.All(retried, line =>
        {
            Assert.Equal(RetryResult.RefusedAgain, line.RetryResult);
            Assert.Equal(TuneFailureKind.NoLock, line.TuneFailure);
            Assert.Equal([RecordingFault.TuneFailed], line.Faults);
        });
        Assert.Equal(RetryGiveUp.AttemptsSpent, gaveUp.GaveUpBecause);
        Assert.Equal(Airs.AddMinutes(3), gaveUp.OccurredAt);
        Assert.Equal([scene.Due.Id], spent.GaveUp);
        Assert.Empty(after.GaveUp);
        Assert.Empty(after.Refused);
    }

    [Fact(DisplayName = "a stream that is not the one expected is never started again, and giving up is written once")]
    public async Task AStreamThatIsNotTheOneExpectedIsNeverStartedAgainAndGivingUpIsWrittenOnce()
    {
        var scene = new Scene(Due(1));
        scene.FailedEarlier(TuneFailureKind.StreamMismatch, Airs);

        RecordingRun first = await scene.TickAsync(Airs.AddMinutes(2));
        RecordingRun second = await scene.TickAsync(Airs.AddMinutes(3));

        ReservationOutcome gaveUp = Assert.Single(scene.Lines(ReservationOutcomeKind.GaveUpRetrying));

        Assert.Empty(scene.Driver.Started);
        Assert.Empty(scene.Reservations.Claimed);
        Assert.Equal(RetryGiveUp.NotTransient, gaveUp.GaveUpBecause);
        Assert.Equal(TuneFailureKind.StreamMismatch, gaveUp.TuneFailure);
        Assert.Equal([scene.Due.Id], first.GaveUp);
        Assert.Empty(second.GaveUp);
        Assert.Empty(scene.Lines(ReservationOutcomeKind.Retried));
    }

    [Fact(DisplayName = "a programme that has ended is not started again, though the margin after it is still open")]
    public async Task AProgrammeThatHasEndedIsNotStartedAgainThoughTheMarginAfterItIsStillOpen()
    {
        var scene = new Scene(Due(1, until: Airs.AddMinutes(30), marginAfter: TimeSpan.FromMinutes(5)));
        scene.FailedEarlier(TuneFailureKind.NoLock, Airs.AddMinutes(20));

        RecordingRun run = await scene.TickAsync(Airs.AddMinutes(26));

        Assert.Empty(scene.Driver.Started);
        Assert.Empty(run.Started);
        Assert.Equal(
            RetryGiveUp.BroadcastOver,
            Assert.Single(scene.Lines(ReservationOutcomeKind.GaveUpRetrying)).GaveUpBecause);
    }

    [Fact(DisplayName = "a programme the guide has withdrawn is not started again")]
    public async Task AProgrammeTheGuideHasWithdrawnIsNotStartedAgain()
    {
        var scene = new Scene(Due(1));
        Programme another = Programme.Discover(
            new ProgrammeBroadcast(
                new ProgrammeId(scene.Due.NetworkId, scene.Due.ServiceId, new EventId(2)),
                new TransportStreamId(32736),
                Airs.AddMinutes(30),
                Airs.AddMinutes(60),
                "The next programme",
                string.Empty,
                false),
            Airs.AddHours(-3));
        another.Heard(Airs.AddMinutes(1));
        scene.Programmes.Programmes.Add(another);
        scene.FailedEarlier(TuneFailureKind.NoLock, Airs);

        await scene.TickAsync(Airs.AddMinutes(2));

        Assert.Empty(scene.Driver.Started);
        Assert.Equal(
            RetryGiveUp.BroadcastOver,
            Assert.Single(scene.Lines(ReservationOutcomeKind.GaveUpRetrying)).GaveUpBecause);
    }

    [Fact(DisplayName = "a channel already set aside as needing attention is not pulled back")]
    public async Task AChannelAlreadySetAsideAsNeedingAttentionIsNotPulledBack()
    {
        CandidateChannel candidate = Candidate();

        for (int failure = 0; failure < RotationBackoff.Default.FailureCeiling; failure++)
        {
            candidate.RecordTuningFailure(RotationBackoff.Default, Airs);
        }

        var scene = new Scene(Due(1), candidate);
        scene.FailedEarlier(TuneFailureKind.NoLock, Airs);

        await scene.TickAsync(Airs.AddMinutes(2));

        Assert.False(candidate.IsInRotation);
        Assert.Empty(scene.Driver.Started);
        Assert.Equal(
            RetryGiveUp.CandidateNeedsAttention,
            Assert.Single(scene.Lines(ReservationOutcomeKind.GaveUpRetrying)).GaveUpBecause);
    }

    [Fact(DisplayName = "a channel that is backing off is waited for past the pause")]
    public async Task AChannelThatIsBackingOffIsWaitedForPastThePause()
    {
        CandidateChannel candidate = Candidate();
        candidate.RecordTuningFailure(RotationBackoff.Default, Airs);
        candidate.RecordTuningFailure(RotationBackoff.Default, Airs);

        var scene = new Scene(Due(1), candidate);
        scene.FailedEarlier(TuneFailureKind.NoLock, Airs);

        RecordingRun resting = await scene.TickAsync(candidate.NextAttemptAt!.Value - TimeSpan.FromTicks(1));
        RecordingRun rested = await scene.TickAsync(candidate.NextAttemptAt!.Value);

        Assert.True(candidate.NextAttemptAt > Airs + Policy.BetweenAttempts);
        Assert.Empty(resting.Started);
        Assert.Single(rested.Started);
        Assert.Single(scene.Driver.Started);
    }

    [Fact(DisplayName = "a start the disk precheck finds no room for is not tried again")]
    public async Task AStartTheDiskPrecheckFindsNoRoomForIsNotTriedAgain()
    {
        var scene = new Scene(Due(1));
        scene.Driver.FreeBytes = 0;
        scene.FailedEarlier(TuneFailureKind.NoData, Airs);

        await scene.TickAsync(Airs.AddMinutes(2));

        ReservationOutcome gaveUp = Assert.Single(scene.Lines(ReservationOutcomeKind.GaveUpRetrying));

        Assert.DoesNotContain(scene.Driver.Log, entry => entry.StartsWith("start:", StringComparison.Ordinal));
        Assert.Equal(RetryGiveUp.PrecheckFailed, gaveUp.GaveUpBecause);
        Assert.Equal([RecordingFault.RefusedByDiskPrecheck], gaveUp.Faults);
    }

    [Fact]
    public async Task AFirstStartIsHeldBackByNoneOfThis()
    {
        var scene = new Scene(Due(1));
        scene.Driver.FreeBytes = 0;

        RecordingRun run = await scene.TickAsync(Airs);

        Assert.Single(run.Started);
        Assert.Empty(run.Retried);
        Assert.Empty(scene.Ledger.Outcomes.Held);
    }

    [Fact]
    public async Task AStartRefusedForWantOfATunerIsLeftToTheTickAsItAlwaysWas()
    {
        var scene = new Scene(Due(1));
        scene.Driver.RefusesToStart = DriverCall<SessionSnapshot>.Refused(
            new DriverProblem(SessionRefusalTitles.NoDeviceFree, []));

        await scene.TickAsync(Airs);

        scene.Driver.RefusesToStart = null;

        RecordingRun run = await scene.TickAsync(Airs.AddSeconds(5));

        Assert.Single(run.Started);
        Assert.Empty(run.Retried);
        Assert.Empty(scene.Lines(ReservationOutcomeKind.Retried));
        Assert.Empty(scene.Lines(ReservationOutcomeKind.GaveUpRetrying));
    }

    private static CandidateChannel Candidate()
        => CandidateChannel.Discover(
            new CandidateChannelId(Guid.NewGuid()),
            new NetworkId(32736),
            new ServiceId(1024),
            TuningParameters.Terrestrial(27),
            Airs.AddDays(-1));

    private sealed class GuideThatBreaksFor(ProgrammeId broken, Exception failure) : IAnnouncedProgrammes
    {
        public Task<Programme?> FindAsync(ProgrammeId id, CancellationToken cancellationToken)
            => id.Equals(broken) ? throw failure : Task.FromResult<Programme?>(null);

        public Task<DateTime?> HeardWholeAtAsync(int networkId, int serviceId, CancellationToken cancellationToken)
            => Task.FromResult<DateTime?>(null);
    }

    private sealed class Scene
    {
        private readonly TuningResolution resolution;

        public Scene(RecordingTick due, CandidateChannel? candidate = null)
        {
            Due = due;
            Ledger = new RefusalLedger().Knowing(due);
            Reservations = new PlannedReservations().Holding(due);

            if (candidate is not null)
            {
                Ledger.Candidates.Candidates.Add(candidate);
            }

            resolution = candidate is null
                ? Terrestrial
                : TuningResolution.Tunable(candidate.Id, candidate.Tuning, impaired: false);
        }

        public RecordingTick Due { get; }

        public RefusalLedger Ledger { get; }

        public PlannedReservations Reservations { get; }

        public HeldRecordings Recordings { get; } = new();

        public RecordingDriver Driver { get; } = new();

        public HeldProgrammes Programmes { get; } = new();

        public HeldDriverObservation Status { get; } = DiskPlacing.ADriverThatChoosesDisks();

        public DiskPrecheckService? Remembering { get; set; }

        public DiskPrecheckService Placing(TimeProvider clock)
            => Remembering ?? DiskPlacing.Service(Driver, clock, Status);

        public IEnumerable<ReservationOutcome> Lines(ReservationOutcomeKind kind)
            => Ledger.Outcomes.Held.Where(line => line.Kind == kind);

        public void FailedEarlier(TuneFailureKind kind, DateTime at)
            => Ledger.Outcomes.Standing(ReservationOutcome.Record(
                ReservationOutcomeId.New(),
                Ledger.Reservations.Held.Single(),
                ReservationOutcomeKind.TuneFailure,
                kind,
                null,
                [RecordingFault.TuneFailed],
                [],
                at));

        public Task<RecordingRun> TickAsync(DateTime at)
        {
            var clock = new HeldMoment(at);
            DiskPrecheckService disks = Placing(clock);

            return new RecordingRound(
                Reservations,
                Recordings,
                Programmes,
                new ResolvedTuning(resolution),
                Ledger.Disks,
                disks,
                Driver,
                new ProgramExtensionFollower(
                    Recordings,
                    Programmes,
                    Driver,
                    new EndsAlreadyAsked(),
                    Settings,
                    NullLogger<ProgramExtensionFollower>.Instance),
                Ledger.Reporter,
                Ledger.Retries(Programmes, disks, Settings, Policy),
                Settings,
                clock,
                new TroublesAlreadyTold(),
                NullLogger<RecordingRound>.Instance).RunAsync(CancellationToken.None);
        }
    }
}
