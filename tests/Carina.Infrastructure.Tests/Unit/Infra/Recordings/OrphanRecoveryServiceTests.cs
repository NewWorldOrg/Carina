using Carina.Domain.Channels;
using Carina.Domain.Driver;
using Carina.Domain.Programmes;
using Carina.Domain.Recordings;
using Carina.Infrastructure.Recordings;
using Carina.Infrastructure.Tests.Fixtures;
using Carina.Infrastructure.Tests.Fixtures.Recordings;
using Carina.TestSupport;

using Microsoft.Extensions.Logging;

using Puppis.Contracts;

using static Carina.Infrastructure.Tests.Fixtures.Recordings.RecordingStreamFixture;

using EventId = Carina.Domain.Programmes.EventId;

namespace Carina.Infrastructure.Tests.Unit.Infra.Recordings;

[Trait("Category", "Unit")]
public sealed class OrphanRecoveryServiceTests
{
    private const long WhatLandedBeforeTheDiskFilled = 4_096_000;

    private static readonly DateTime Now = Airs.AddMinutes(10);

    private static readonly ProgrammeId Broadcast =
        new(new NetworkId(32736), new ServiceId(1025), new EventId(9));

    private static readonly CancellationToken Cancel = CancellationToken.None;

    [Fact]
    public async Task ARecordingTheDriverIsStillWritingIsTakenBackUpAndNothingIsAskedOfIt()
    {
        var ledger = new StreamLedger();
        Recording running = InFlight(Airs, Airs.AddMinutes(30), deviceId: null);
        ledger.Hold(running);

        var driver = new WatchedDriver();
        OrphanRecovered recovered = await Recovery(ledger, driver, new WatchClock(Now))
            .RecoverAsync(Hello(), [Writing(running)], Cancel);

        Assert.Equal(new OrphanRecovered(1, 1, 0, 0, 0), recovered);
        Assert.Empty(driver.Started);
        Assert.Empty(driver.Stopped);
        Assert.True(ledger.Read(running.Id).IsInFlight);
        Assert.Equal("adapter1", ledger.Read(running.Id).TunerDeviceId?.Value);
    }

    [Fact]
    public async Task ARecordingLeftRunningWhileItsBroadcastCarriesOnGoesBackOntoAStream()
    {
        var ledger = new StreamLedger();
        Recording running = InFlight(Airs, Airs.AddMinutes(30));
        ledger.Hold(running);

        var driver = new WatchedDriver { WhenStarted = Live(running, Now) };
        OrphanRecovered recovered = await Recovery(ledger, driver, new WatchClock(Now))
            .RecoverAsync(Hello(), [], Cancel);

        Assert.Equal(new OrphanRecovered(1, 0, 1, 0, 0), recovered);

        StartSessionRequest asked = Assert.Single(driver.Started);

        Assert.Equal(RecordingSessions.Named(running.Id), asked.SessionId);
        Assert.Equal(running.Id.Wire, asked.RecordingId);
        Assert.Equal(running.OutputRoot.Value, asked.OutputRoot);
        Assert.Equal(SessionPurpose.Recording, asked.Purpose);

        Recording carried = ledger.Read(running.Id);

        Assert.True(carried.IsInFlight);
        Assert.Equal(1, carried.ResumeCount);
        Assert.Equal(
            RecordingFault.LeftRunningUnwatched,
            Assert.Single(carried.Interruptions).Fault);
        Assert.False(Assert.Single(carried.Interruptions).IsOpen);
    }

    [Fact]
    public async Task ARecordingWhoseBroadcastIsOverIsMarkedForWhatWasLeftOfIt()
    {
        var ledger = new StreamLedger();
        Recording running = InFlight(Airs, Now.AddMinutes(-1));
        ledger.Hold(running);

        var driver = new WatchedDriver();
        OrphanRecovered recovered = await Recovery(
                ledger,
                driver,
                new WatchClock(Now),
                new WeighedFiles { Weighs = 900_000_000 })
            .RecoverAsync(Hello(), [], Cancel);

        Assert.Equal(new OrphanRecovered(1, 0, 0, 1, 0), recovered);

        Recording ended = ledger.Read(running.Id);

        Assert.Equal(RecordingOutcome.Truncated, ended.Outcome);
        Assert.Equal(900_000_000, ended.FileSizeObserved);
        Assert.Equal(
            [RecordingFault.LeftRunningUnwatched],
            ended.OutcomeDetail.Select(detail => detail.Fault).ToArray());
        Assert.Empty(driver.Started);
        Assert.Empty(driver.Stopped);
    }

    [Fact]
    public async Task ARecordingThisSideHadAlreadyAskedToStopIsStillNeverCalledComplete()
    {
        var ledger = new StreamLedger();
        Recording running = InFlight(Airs, Now.AddMinutes(-1));

        running.Abort(Now.AddMinutes(-1));
        ledger.Hold(running);

        OrphanRecovered recovered = await Recovery(
                ledger,
                new WatchedDriver(),
                new WatchClock(Now),
                new WeighedFiles { Weighs = 900_000_000 })
            .RecoverAsync(Hello(), [], Cancel);

        Assert.Equal(1, recovered.Marked);

        RecordingOutcome? outcome = ledger.Read(running.Id).Outcome;

        Assert.NotEqual(RecordingOutcome.Complete, outcome);
        Assert.Contains(outcome!.Value, OrphanRecovery.OutcomesItCanWrite);
    }

    [Fact]
    public async Task ARecordingWhoseFileHoldsNothingIsAFailureThatSaysNothingLanded()
    {
        var ledger = new StreamLedger();
        Recording running = InFlight(Airs, Now.AddMinutes(-1));
        ledger.Hold(running);

        await Recovery(ledger, new WatchedDriver(), new WatchClock(Now), new WeighedFiles { Weighs = 0 })
            .RecoverAsync(Hello(), [], Cancel);

        Recording ended = ledger.Read(running.Id);

        Assert.Equal(RecordingOutcome.Failed, ended.Outcome);
        Assert.Equal(
            [RecordingFault.LeftRunningUnwatched, RecordingFault.NothingLanded],
            ended.OutcomeDetail.Select(detail => detail.Fault).ToArray());
    }

    [Theory]
    [InlineData(0L, LogLevel.Error)]
    [InlineData(3_400_000_000L, LogLevel.Warning)]
    public async Task ARecordingMarkedForWhatWasLeftIsAnErrorOnlyWhenNothingWasLeft(long weighs, LogLevel level)
    {
        var ledger = new StreamLedger();
        Recording running = InFlight(Airs, Now.AddMinutes(-1));
        ledger.Hold(running);
        WrittenLines log = new();

        await Recovery(
                ledger,
                new WatchedDriver(),
                new WatchClock(Now),
                new WeighedFiles { Weighs = weighs },
                logger: log.For<OrphanRecoveryService>())
            .RecoverAsync(Hello(), [], Cancel);

        WrittenLine ended = Assert.Single(log.Starting("Recording " + running.Id.Wire + " was over"));

        Assert.Equal(level, ended.Level);
        Assert.Equal(running.Id.Wire, ended.Value("Recording"));
    }

    [Fact(DisplayName = "a recording over with nothing writing it is not marked while its file does not say how large it is in time, and is marked with its weight once it does")]
    public async Task ARecordingIsMarkedOnceItsFileSaysHowLargeItIs()
    {
        var ledger = new StreamLedger();
        Recording running = InFlight(Airs, Now.AddMinutes(-1));
        ledger.Hold(running);
        WeighedFiles files = new() { Weighs = 900_000_000, Unanswered = true };
        OrphanRecoveryService recovery = Recovery(ledger, new WatchedDriver(), new WatchClock(Now), files);

        await recovery.RecoverAsync(Hello(), [], Cancel);
        Recording left = ledger.Read(running.Id);
        files.Unanswered = false;
        await recovery.RecoverAsync(Hello(), [], Cancel);
        Recording marked = ledger.Read(running.Id);

        Assert.True(left.IsInFlight);
        Assert.Null(left.Outcome);
        Assert.Empty(left.OutcomeDetail);
        Assert.Equal(RecordingOutcome.Truncated, marked.Outcome);
        Assert.Equal(900_000_000, marked.FileSizeObserved);
    }

    [Fact(DisplayName = "a recording left by a stream that ended on a full disk is not failed while its file does not say how large it is in time, and is failed with its weight once it does")]
    public async Task ARecordingIsFailedOnAFullDiskOnceItsFileSaysHowLargeItIs()
    {
        var ledger = new StreamLedger();
        Recording running = InFlight(Airs, Airs.AddMinutes(30));
        ledger.Hold(running);
        WeighedFiles files = new() { Weighs = WhatLandedBeforeTheDiskFilled, Unanswered = true };
        OrphanRecoveryService recovery = Recovery(ledger, new WatchedDriver(), new WatchClock(Now), files);

        await recovery.RecoverAsync(Hello(), [FilledTheDisk(running)], Cancel);
        Recording left = ledger.Read(running.Id);
        files.Unanswered = false;
        await recovery.RecoverAsync(Hello(), [FilledTheDisk(running)], Cancel);
        Recording failed = ledger.Read(running.Id);

        Assert.True(left.IsInFlight);
        Assert.Empty(left.OutcomeDetail);
        Assert.Equal(RecordingOutcome.Failed, failed.Outcome);
        Assert.Equal(WhatLandedBeforeTheDiskFilled, failed.FileSizeObserved);
    }

    [Fact]
    public async Task ARecordingRecoveryFailsOnAFullDiskIsWrittenAsAnError()
    {
        var ledger = new StreamLedger();
        Recording running = InFlight(Airs, Airs.AddMinutes(30));
        ledger.Hold(running);
        WrittenLines log = new();

        await Recovery(
                ledger,
                new WatchedDriver(),
                new WatchClock(Now),
                new WeighedFiles { Weighs = WhatLandedBeforeTheDiskFilled },
                logger: log.For<OrphanRecoveryService>())
            .RecoverAsync(Hello(), [FilledTheDisk(running)], Cancel);

        WrittenLine failed = Assert.Single(log.At(LogLevel.Error));

        Assert.Equal(running.Id.Wire, failed.Value("Recording"));
        Assert.Contains("for want of room on the disk", failed.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ARecordingWhoseFileCouldNotBeWeighedSaysThatTooAndIsAFailure()
    {
        var ledger = new StreamLedger();
        Recording running = InFlight(Airs, Now.AddMinutes(-1));
        ledger.Hold(running);

        await Recovery(ledger, new WatchedDriver(), new WatchClock(Now), new WeighedFiles { Weighs = null })
            .RecoverAsync(Hello(), [], Cancel);

        Recording ended = ledger.Read(running.Id);

        Assert.Equal(RecordingOutcome.Failed, ended.Outcome);
        Assert.Equal(
            [RecordingFault.LeftRunningUnwatched, RecordingFault.SizeUnobserved],
            ended.OutcomeDetail.Select(detail => detail.Fault).ToArray());
    }

    [Fact]
    public async Task ADriverThatCameBackAsAnotherInstanceIsToldApartFromOneWhoseSessionWentAway()
    {
        var ledger = new StreamLedger();
        Recording first = InFlight(Airs, Airs.AddMinutes(30));
        ledger.Hold(first);

        var driver = new WatchedDriver();
        OrphanRecoveryService recovery = Recovery(
            ledger,
            driver,
            new WatchClock(Now),
            new WeighedFiles { Weighs = 900_000_000 });

        await recovery.RecoverAsync(Hello(), [Writing(first)], Cancel);

        Recording second = InFlight(Airs, Now.AddMinutes(-1));
        ledger.Hold(second);

        await recovery.RecoverAsync(Hello("driver-2"), [], Cancel);

        Assert.Equal(
            RecordingFault.DriverReplaced,
            ledger.Read(second.Id).OutcomeDetail.Select(detail => detail.Fault).First());
    }

    [Fact]
    public async Task ABroadcastTheGuideNoLongerAnnouncesIsNotPutBackOntoAStream()
    {
        var ledger = new StreamLedger();
        Recording running = InFlight(Airs, Airs.AddMinutes(30));
        ledger.Hold(running);

        var driver = new WatchedDriver();
        OrphanRecovered recovered = await Recovery(
                ledger,
                driver,
                new WatchClock(Now),
                new WeighedFiles { Weighs = 900_000_000 },
                Withdrawn())
            .RecoverAsync(Hello(), [], Cancel);

        Assert.Equal(new OrphanRecovered(1, 0, 0, 1, 0), recovered);
        Assert.Empty(driver.Started);
        Assert.Equal(RecordingOutcome.Truncated, ledger.Read(running.Id).Outcome);
    }

    [Fact]
    public async Task ARecordingTheDriverWillNotTakeBackStaysInterruptedAndInFlight()
    {
        var ledger = new StreamLedger();
        Recording running = InFlight(Airs, Airs.AddMinutes(30));
        ledger.Hold(running);

        var driver = new WatchedDriver();
        OrphanRecovered recovered = await Recovery(ledger, driver, new WatchClock(Now))
            .RecoverAsync(Hello(), [], Cancel);

        Assert.Equal(new OrphanRecovered(1, 0, 0, 0, 1), recovered);

        Recording waiting = ledger.Read(running.Id);

        Assert.True(waiting.IsInFlight);
        Assert.True(Assert.Single(waiting.Interruptions).IsOpen);
        Assert.Empty(driver.Stopped);
    }

    [Fact]
    public async Task ARecordingOnAServiceNothingCanTuneAnyMoreIsLeftWhereItIs()
    {
        var ledger = new StreamLedger();
        Recording running = InFlight(Airs, Airs.AddMinutes(30));
        ledger.Hold(running);

        var driver = new WatchedDriver();
        OrphanRecovered recovered = await Recovery(
                ledger,
                driver,
                new WatchClock(Now),
                tuning: TuningResolution.Refused(TuningRefusal.NoSelectedChannel))
            .RecoverAsync(Hello(), [], Cancel);

        Assert.Equal(new OrphanRecovered(1, 0, 0, 0, 1), recovered);
        Assert.Empty(driver.Started);
        Assert.True(ledger.Read(running.Id).IsInFlight);
    }

    [Fact]
    public async Task ARecordingThatAlreadyEndedIsNotOneRecoveryHasAnythingToSayAbout()
    {
        var ledger = new StreamLedger();
        OrphanRecovered recovered = await Recovery(ledger, new WatchedDriver(), new WatchClock(Now))
            .RecoverAsync(Hello(), [], Cancel);

        Assert.Equal(OrphanRecovered.Nothing, recovered);
    }

    [Fact]
    public async Task ASessionTheDriverHasAlreadyConcludedIsNotOneToTakeBackUp()
    {
        var ledger = new StreamLedger();
        Recording running = InFlight(Airs, Now.AddMinutes(-1));
        ledger.Hold(running);

        var driver = new WatchedDriver();
        OrphanRecovered recovered = await Recovery(
                ledger,
                driver,
                new WatchClock(Now),
                new WeighedFiles { Weighs = 900_000_000 })
            .RecoverAsync(Hello(), [Concluded(running)], Cancel);

        Assert.Equal(new OrphanRecovered(1, 0, 0, 1, 0), recovered);
    }

    [Fact]
    public async Task ARecordingTheDriverStoppedAtTheEndItWasOpenedWithIsLeftForThePassThatJudgesIt()
    {
        var ledger = new StreamLedger();
        DateTime told = Now.AddMinutes(-1);
        Recording running = InFlight(Airs, told);

        running.Wrote(told - Airs);
        running.Measure(DropCounters.Unmeasured, DropTimeline.Unlocated, null, 0, told, Airs);
        ledger.Hold(running);

        var driver = new WatchedDriver();
        driver.Holding[RecordingSessions.Named(running.Id)] = Over(running, endsAt: told);
        var files = new WeighedFiles { Weighs = 1_030_000_000 };

        OrphanRecovered recovered = await Recovery(ledger, driver, new WatchClock(Now), files)
            .RecoverAsync(
                Hello(),
                [Concluded(running) with { StopReason = SessionStopReason.EndTimeReached, EndsAt = told }],
                Cancel);

        Assert.Equal(new OrphanRecovered(1, 0, 0, 0, 0), recovered);
        Assert.True(ledger.Read(running.Id).IsInFlight);

        await Supervisor(ledger, driver, new WatchClock(Now), files).WatchAsync(Cancel);

        Recording read = ledger.Read(running.Id);

        Assert.Equal(RecordingOutcome.Complete, read.Outcome);
        Assert.Empty(read.OutcomeDetail);
        Assert.Equal(told, read.AbortedAt);
        Assert.Empty(driver.Started);
    }

    [Theory]
    [InlineData(SessionStopReason.DeviceFailed)]
    [InlineData(SessionStopReason.Preempted)]
    public async Task ASessionThatEndedForAnyOtherReasonIsStillMarkedForWhatWasLeftOfIt(SessionStopReason reason)
    {
        var ledger = new StreamLedger();
        Recording running = InFlight(Airs, Now.AddMinutes(-1));
        ledger.Hold(running);

        OrphanRecovered recovered = await Recovery(
                ledger,
                new WatchedDriver(),
                new WatchClock(Now),
                new WeighedFiles { Weighs = 900_000_000 })
            .RecoverAsync(Hello(), [Concluded(running) with { StopReason = reason }], Cancel);

        Assert.Equal(new OrphanRecovered(1, 0, 0, 1, 0), recovered);
        Assert.Equal(RecordingOutcome.Truncated, ledger.Read(running.Id).Outcome);
    }

    [Fact]
    public async Task OneRecordingThatCannotBeTakenBackDoesNotStopTheNextFromBeing()
    {
        var ledger = new StreamLedger();
        Recording awkward = InFlight(Airs, Now.AddMinutes(-2), eventId: 9);
        Recording ordinary = InFlight(Airs, Now.AddMinutes(-1), eventId: 11);

        ledger.Hold(awkward, ordinary);
        ledger.AfterFinding = () => throw new InvalidOperationException("The ledger would not answer.");

        OrphanRecovered recovered = await Recovery(
                ledger,
                new WatchedDriver(),
                new WatchClock(Now),
                new WeighedFiles { Weighs = 900_000_000 })
            .RecoverAsync(Hello(), [], Cancel);

        Assert.Equal(2, recovered.Found);
        Assert.Equal(1, recovered.Marked);
    }

    [Fact]
    public async Task ARecordingWhoseDiskFilledIsNotPutBackOnAStreamByRecovery()
    {
        var ledger = new StreamLedger();
        Recording running = InFlight(Airs, Airs.AddMinutes(30));
        ledger.Hold(running);

        var driver = new WatchedDriver { WhenStarted = Live(running, Now) };
        OrphanRecovered recovered = await Recovery(
                ledger,
                driver,
                new WatchClock(Now),
                new WeighedFiles { Weighs = WhatLandedBeforeTheDiskFilled })
            .RecoverAsync(Hello(), [FilledTheDisk(running)], Cancel);

        Recording read = ledger.Read(running.Id);

        Assert.Empty(driver.Started);
        Assert.Equal(1, recovered.Marked);
        Assert.False(read.IsInFlight);
        Assert.Equal(RecordingOutcome.Failed, read.Outcome);
        Assert.Equal(RecordingFault.DiskExhausted, Assert.Single(read.OutcomeDetail).Fault);
        Assert.Equal(WhatLandedBeforeTheDiskFilled, read.FileSizeObserved);
        Assert.Empty(read.Interruptions);
    }

    [Fact]
    public async Task ADiskThatFilledIsNamedEvenWhenTheBroadcastWasOverByTheTimeRecoveryLooked()
    {
        var ledger = new StreamLedger();
        Recording running = InFlight(Airs, Now.AddMinutes(-1));
        ledger.Hold(running);

        var driver = new WatchedDriver();

        await Recovery(
                ledger,
                driver,
                new WatchClock(Now),
                new WeighedFiles { Weighs = WhatLandedBeforeTheDiskFilled })
            .RecoverAsync(Hello(), [FilledTheDisk(running)], Cancel);

        Recording read = ledger.Read(running.Id);

        Assert.Empty(driver.Started);
        Assert.Equal(RecordingOutcome.Failed, read.Outcome);
        Assert.Equal(RecordingFault.DiskExhausted, Assert.Single(read.OutcomeDetail).Fault);
    }

    [Theory]
    [InlineData(null, RecordingFault.SizeUnobserved)]
    [InlineData(0L, RecordingFault.NothingLanded)]
    public async Task AFullDiskUnderAFileThatWeighsNothingKnownSaysWhichOfTheTwoItWas(
        long? weighs,
        RecordingFault said)
    {
        var ledger = new StreamLedger();
        Recording running = InFlight(Airs, Airs.AddMinutes(30));
        ledger.Hold(running);

        await Recovery(ledger, new WatchedDriver(), new WatchClock(Now), new WeighedFiles { Weighs = weighs })
            .RecoverAsync(Hello(), [FilledTheDisk(running)], Cancel);

        Recording read = ledger.Read(running.Id);

        Assert.Equal(RecordingOutcome.Failed, read.Outcome);
        Assert.Equal(
            [RecordingFault.DiskExhausted, said],
            read.OutcomeDetail.Select(detail => detail.Fault).ToArray());
        Assert.Equal(0, read.FileSizeObserved);
    }

    [Theory]
    [InlineData(SessionStopReason.RecordingFailed, null)]
    [InlineData(SessionStopReason.DeviceFailed, SessionRefusalTitles.DiskFull)]
    public async Task ASessionThatDidNotEndOnAFullDiskIsStillOneRecoveryPutsBackOnAStream(
        SessionStopReason reason,
        string? title)
    {
        var ledger = new StreamLedger();
        Recording running = InFlight(Airs, Airs.AddMinutes(30));
        ledger.Hold(running);

        var driver = new WatchedDriver { WhenStarted = Live(running, Now) };

        await Recovery(ledger, driver, new WatchClock(Now))
            .RecoverAsync(
                Hello(),
                [
                    Concluded(running) with
                    {
                        State = SessionState.Failed,
                        StopReason = reason,
                        FailureTitle = title,
                    },
                ],
                Cancel);

        Recording read = ledger.Read(running.Id);

        Assert.NotEmpty(driver.Started);
        Assert.True(read.IsInFlight);
        Assert.Equal(RecordingFault.LeftRunningUnwatched, Assert.Single(read.Interruptions).Fault);
    }

    [Fact]
    public async Task ABreakOpenedForADriverThatIsGoneBeginsAtTheLastWriteToTheFile()
    {
        var ledger = new StreamLedger();
        Recording recording = InFlight(Airs, Airs.AddMinutes(30));
        ledger.Hold(recording);
        OrphanRecoveryService recovery = Recovery(
            ledger,
            new WatchedDriver(),
            new WatchClock(Now),
            new WeighedFiles { Weighs = 900_000_000, LastWritten = Now.AddSeconds(-112) });

        await recovery.RecoverAsync(Hello(), [Writing(recording)], Cancel);
        await recovery.RecoverAsync(Hello("driver-2"), [], Cancel);

        Interruption opened = Assert.Single(ledger.Read(recording.Id).Interruptions);

        Assert.Equal(RecordingFault.DriverReplaced, opened.Fault);
        Assert.Equal(Now.AddSeconds(-112), opened.OccurredAt);
    }

    [Fact]
    public async Task ARecordingTheDriverCouldNotBeReachedForSaysSoWithWhatWasThrownAndStaysInterrupted()
    {
        StreamLedger ledger = new();
        Recording running = InFlight(Airs, Airs.AddMinutes(30));
        ledger.Hold(running);
        IOException thrown = new("the socket was not there");
        WrittenLines log = new();

        await Recovery(
                ledger,
                new WatchedDriver
                {
                    WhenStarted = DriverCall<SessionSnapshot>.Unreachable("the driver did not answer", thrown),
                },
                new WatchClock(Now),
                logger: log.For<OrphanRecoveryService>())
            .RecoverAsync(Hello(), [], Cancel);

        WrittenLine refused = Assert.Single(log.At(LogLevel.Warning));

        Assert.Same(thrown, refused.Thrown);
        Assert.Equal(running.Id.Wire, refused.Only("Recording"));
        Assert.Equal(nameof(DriverCallOutcome.Unreachable), refused.Only("Outcome"));
        Assert.Equal("the driver did not answer", refused.Only("Reason"));
        Assert.True(ledger.Read(running.Id).IsInterrupted);
    }

    [Fact]
    public async Task ARecordingThatCarriesOnIsAWarningThatSaysFromWhenUntilWhenNothingWasWrittenToItsFile()
    {
        StreamLedger ledger = new();
        Recording running = InFlight(Airs, Airs.AddMinutes(30));
        ledger.Hold(running);
        WrittenLines log = new();

        await Recovery(
                ledger,
                new WatchedDriver { WhenStarted = Live(running, Now) },
                new WatchClock(Now),
                new WeighedFiles { Weighs = 900_000_000, LastWritten = Now.AddSeconds(-81) },
                logger: log.For<OrphanRecoveryService>())
            .RecoverAsync(Hello(), [], Cancel);

        WrittenLine carried = Assert.Single(log.At(LogLevel.Warning));

        Assert.Equal(running.Id.Wire, carried.Only("Recording"));
        Assert.Equal(Now.AddSeconds(-81), carried.Value("From"));
        Assert.Equal(Now, carried.Value("Until"));
        Assert.Equal(81d, carried.Value("Seconds"));
        Assert.Contains("81 second(s)", carried.Text, StringComparison.Ordinal);
        Assert.Contains("carries on into the file it already has", carried.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ARecordingThatCarriesOnPastAFileWhoseLastWriteCouldNotBeReadDoesNotMakeUpHowLongItWasSilent()
    {
        StreamLedger ledger = new();
        Recording running = InFlight(Airs, Airs.AddMinutes(30));
        ledger.Hold(running);
        WrittenLines log = new();

        await Recovery(
                ledger,
                new WatchedDriver { WhenStarted = Live(running, Now) },
                new WatchClock(Now),
                new WeighedFiles { Weighs = 900_000_000, LastWritten = null },
                logger: log.For<OrphanRecoveryService>())
            .RecoverAsync(Hello(), [], Cancel);

        WrittenLine carried = Assert.Single(log.At(LogLevel.Warning));

        Assert.Equal(Now, carried.Value("Until"));
        Assert.DoesNotContain(carried.Values, value => value.Key is "From" or "Seconds");
        Assert.Contains("is not known", carried.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheSummaryOfWhatRecoveryDidStaysInformation()
    {
        StreamLedger ledger = new();
        Recording running = InFlight(Airs, Airs.AddMinutes(30));
        ledger.Hold(running);
        WrittenLines log = new();

        await Recovery(
                ledger,
                new WatchedDriver { WhenStarted = Live(running, Now) },
                new WatchClock(Now),
                logger: log.For<OrphanRecoveryService>())
            .ReadoptAsync(Hello(), [], Cancel);

        WrittenLine summary = Assert.Single(log.At(LogLevel.Information));

        Assert.StartsWith("Of 1 recording(s) the ledger still called running", summary.Text, StringComparison.Ordinal);
    }

    private static SessionSnapshot Writing(Recording recording)
        => new(
            RecordingSessions.Named(recording.Id),
            SessionPurpose.Recording,
            "adapter1",
            SessionState.Active,
            Airs)
        {
            RecordingId = recording.Id.Wire,
            OutputRoot = recording.OutputRoot.Value,
        };

    private static SessionSnapshot FilledTheDisk(Recording recording)
        => Concluded(recording) with
        {
            State = SessionState.Failed,
            StopReason = SessionStopReason.RecordingFailed,
            FailureTitle = SessionRefusalTitles.DiskFull,
        };

    private static SessionSnapshot Concluded(Recording recording)
        => Writing(recording) with
        {
            State = SessionState.Stopped,
            Concluded = true,
        };

    private static DriverHello Hello(string instanceId = "driver-1")
        => new(DriverProtocol.Version, instanceId, [DriverCapabilities.Recording]);

    private static HeldProgrammes Withdrawn()
    {
        var guide = new HeldProgrammes();
        Programme elsewhere = Programme.Discover(
            new ProgrammeBroadcast(
                new ProgrammeId(Broadcast.NetworkId, Broadcast.ServiceId, new EventId(10)),
                new TransportStreamId(32736),
                Airs.AddHours(2),
                Airs.AddHours(3),
                "The next programme",
                string.Empty,
                false),
            Airs);

        elsewhere.Heard(Airs);
        guide.Programmes.Add(elsewhere);

        return guide;
    }
}
