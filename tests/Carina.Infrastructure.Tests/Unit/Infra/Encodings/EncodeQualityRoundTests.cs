using Carina.Domain.Channels;
using Carina.Domain.Encodings;
using Carina.Domain.Integrity;
using Carina.Domain.Machines;
using Carina.Domain.Recordings;
using Carina.Infrastructure.Encodings;
using Carina.Infrastructure.Recordings;
using Carina.Infrastructure.Tests.Fixtures;
using Carina.Infrastructure.Tests.Fixtures.Encodings;
using Carina.Infrastructure.Tests.Fixtures.Integrity;
using Carina.TestSupport;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Carina.Infrastructure.Tests.Unit.Infra.Encodings;

[Trait("Category", "Unit")]
public sealed class EncodeQualityRoundTests : IDisposable
{
    private static readonly CancellationToken Cancel = CancellationToken.None;

    private static readonly DateTimeOffset Noon = new(2026, 12, 19, 12, 0, 0, TimeSpan.Zero);

    private static readonly OutputRoot Encodes = new("encodes");

    private static readonly MachineCapabilities WithACard = MachineCapabilities.Of(
        CardStanding.Usable,
        [Faculty.EncodeH264OnTheProcessor, Faculty.EncodeH264OnTheCard, Faculty.EncodeH265OnTheCard],
        string.Empty);

    private static readonly EncodeQualityCase OnTheCard = new(
        "6.1",
        EncodeEncoder.Nvenc,
        EncodeCodec.H265,
        EncodeResolution.AsSource,
        Deinterlace.EveryField);

    private readonly TempTree shelf = new();

    private readonly HandTurnedClock clock = new(Noon);

    private readonly EncodeQualityInHand inHand = new();

    private readonly WrittenLines log = new();

    private readonly ScriptedQualityProgramme programme = new();

    private readonly OneQualitySource samples = new(new EncodeQualitySource("/rec/a.ts", new ServiceId(1024)));

    private readonly HeldEncodeAutoRun rows = new();

    private readonly HeldEncodeProfiles profiles = new();

    private readonly HeldEncodeDestinations destinations = new();

    private readonly HeldEncodeQualityMeasurements measurements = new();

    private readonly HeldEncodeJobs jobs = new();

    private readonly AskedMachine machine = new() { Can = WithACard };

    private Busyness busy = new(false, false, null);

    private bool holdsARoot = true;

    private EncodeEncoder prefer = EncodeEncoder.Nvenc;

    public void Dispose() => shelf.Dispose();

    [Fact(DisplayName = "an idle machine whose settings were never measured measures them, writes the result and the profile that encodes with it")]
    public async Task AnIdleMachineMeasuresWhatWasNeverMeasured()
    {
        programme.CoarsestThatHolds = 23;

        EncodeQualityLook look = await Round().LookAsync(Cancel);

        EncodeQualityMeasurement written = Assert.Single(measurements.Measurements);
        EncodeProfile profile = Assert.Single(profiles.Profiles);

        Assert.Equal(EncodeQualityLook.Written, look);
        Assert.Equal((EncodeQualityOutcome.Measured, 23, OnTheCard), (written.Outcome, written.Quantiser, written.Case));
        Assert.Equal(23, profile.VaapiRateControl.Quantiser);
        Assert.Equal(EncodeProfileDefaults.RateFactor, profile.SoftwareRateControl.RateFactor);
        Assert.Null(inHand.Measuring);
        Assert.Empty(Directory.EnumerateFiles(shelf.Root));
    }

    [Fact(DisplayName = "a profile already in use is retired for one at the measured value, and a job queued before keeps the row it named")]
    public async Task AProfileInUseIsRetiredForOneAtTheMeasuredValue()
    {
        EncodeSetAgreement before = Assert.IsType<EncodeSetAgreement>(await Sets().AgreeAsync(await Grounds().ReadAsync(Cancel), Noon.UtcDateTime, Cancel));
        programme.CoarsestThatHolds = 22;

        await Round().LookAsync(Cancel);

        EncodeProfile standing = Assert.Single(profiles.Profiles, profile => !profile.IsRetired);
        Assert.Equal(2, profiles.Profiles.Count);
        Assert.True(before.Rows.Profile.IsRetired);
        Assert.Equal(EncodeProfileDefaults.Quantiser, before.Rows.Profile.VaapiRateControl.Quantiser);
        Assert.Equal(22, standing.VaapiRateControl.Quantiser);
        Assert.Equal(standing.Id, Assert.Single(destinations.Destinations, destination => !destination.IsRetired).DefaultProfileId);
    }

    [Fact(DisplayName = "once measured, the next look measures nothing")]
    public async Task OnceMeasuredTheNextLookMeasuresNothing()
    {
        await Round().LookAsync(Cancel);
        int ran = programme.Ran.Count;

        EncodeQualityLook again = await Round().LookAsync(Cancel);

        Assert.Equal(EncodeQualityLook.NothingIsDue, again);
        Assert.Equal(ran, programme.Ran.Count);
        Assert.Single(measurements.Measurements);
    }

    [Fact(DisplayName = "a measurement asked for again runs at the next idle look, and the value it chooses replaces the one in use")]
    public async Task AMeasurementAskedForAgainRuns()
    {
        programme.CoarsestThatHolds = 23;
        await Round().LookAsync(Cancel);
        clock.Turn(TimeSpan.FromHours(1));
        await Quality().AskAsync(OnTheCard, Cancel);
        programme.CoarsestThatHolds = 25;

        EncodeQualityLook look = await Round().LookAsync(Cancel);

        Assert.Equal(EncodeQualityLook.Written, look);
        Assert.Equal(
            [EncodeQualityOutcome.Measured, EncodeQualityOutcome.Asked, EncodeQualityOutcome.Measured],
            measurements.Measurements.Select(each => each.Outcome));
        Assert.Equal(25, Assert.Single(profiles.Profiles, profile => !profile.IsRetired).VaapiRateControl.Quantiser);
    }

    [Theory(DisplayName = "nothing is started while a recording is being written, someone is watching, or an encode job is queued or running")]
    [InlineData(true, false, null)]
    [InlineData(false, true, null)]
    [InlineData(false, false, EncodeJobStatus.Queued)]
    [InlineData(false, false, EncodeJobStatus.Running)]
    public async Task NothingIsStartedWhileTheMachineIsBusy(bool recording, bool watching, EncodeJobStatus? job)
    {
        busy = new Busyness(recording, watching, null);
        Hold(job);

        EncodeQualityLook look = await Round().LookAsync(Cancel);

        Assert.Equal(EncodeQualityLook.TheMachineIsBusy, look);
        Assert.Empty(programme.Ran);
        Assert.Empty(measurements.Measurements);
    }

    [Theory(DisplayName = "nothing is started while a recording is reserved to start within the half hour other background work keeps clear, and one later than that holds nothing back")]
    [InlineData(1, EncodeQualityLook.TheMachineIsBusy)]
    [InlineData(30, EncodeQualityLook.TheMachineIsBusy)]
    [InlineData(31, EncodeQualityLook.Written)]
    public async Task NothingIsStartedJustBeforeAReservation(int minutesAhead, EncodeQualityLook expected)
    {
        busy = new Busyness(false, false, Noon.UtcDateTime.AddMinutes(minutesAhead));

        Assert.Equal(expected, await Round().LookAsync(Cancel));
    }

    [Theory(DisplayName = "a job that has ended does not hold a measurement back")]
    [InlineData(EncodeJobStatus.Completed)]
    [InlineData(EncodeJobStatus.Failed)]
    [InlineData(EncodeJobStatus.Cancelled)]
    public async Task AJobThatHasEndedDoesNotHoldAMeasurementBack(EncodeJobStatus ended)
    {
        Hold(ended);

        Assert.Equal(EncodeQualityLook.Written, await Round().LookAsync(Cancel));
    }

    [Theory(DisplayName = "a measurement gives way to a recording, a viewer or an encode job that starts meanwhile: nothing is written, no file is left, what was asked for stays asked, and the next look on a free machine measures from the start")]
    [InlineData(true, false, null)]
    [InlineData(false, true, null)]
    [InlineData(false, false, EncodeJobStatus.Queued)]
    [InlineData(false, false, EncodeJobStatus.Running)]
    public async Task AMeasurementGivesWayToWhatStartsMeanwhile(bool recording, bool watching, EncodeJobStatus? job)
    {
        await Round().LookAsync(Cancel);
        await Quality().AskAsync(OnTheCard, Cancel);
        int profilesBefore = profiles.Profiles.Count;
        programme.Ran.Clear();
        programme.WhenRunning = arguments =>
        {
            if (!arguments.Contains("hevc_nvenc") || jobs.Jobs.Count > 0 || busy.Recording || busy.Watching)
            {
                return;
            }

            busy = new Busyness(recording, watching, null);
            Hold(job);
        };

        EncodeQualityLook gaveWay = await Round().LookAsync(Cancel);
        int encodesBeforeItGaveWay = programme.Encodes.Count();
        EncodeQualityLook stillBusy = await Round().LookAsync(Cancel);

        busy = new Busyness(false, false, null);
        jobs.Jobs.Clear();
        programme.WhenRunning = null;
        programme.CoarsestThatHolds = 22;

        EncodeQualityLook free = await Round().LookAsync(Cancel);

        Assert.Equal([EncodeQualityLook.GaveWay, EncodeQualityLook.TheMachineIsBusy, EncodeQualityLook.Written], [gaveWay, stillBusy, free]);
        Assert.Equal(FfmpegQualityInvocation.SampleStarts.Count * 2, encodesBeforeItGaveWay);
        Assert.Equal(
            [EncodeQualityOutcome.Measured, EncodeQualityOutcome.Asked, EncodeQualityOutcome.Measured],
            measurements.Measurements.Select(each => each.Outcome));
        Assert.Equal(profilesBefore + 1, profiles.Profiles.Count);
        Assert.Equal(22, Assert.Single(profiles.Profiles, profile => !profile.IsRetired).VaapiRateControl.Quantiser);
        Assert.Null(inHand.Measuring);
        Assert.Empty(Directory.EnumerateFiles(shelf.Root));
    }

    [Fact(DisplayName = "a measurement that has begun is not stopped by a reservation that comes within the half hour meanwhile")]
    public async Task AMeasurementThatHasBegunIsNotStoppedByAReservationComingUp()
    {
        programme.WhenRunning = _ => busy = new Busyness(false, false, Noon.UtcDateTime.AddMinutes(5));

        EncodeQualityLook look = await Round().LookAsync(Cancel);

        Assert.Equal(EncodeQualityLook.Written, look);
        Assert.Equal(EncodeQualityOutcome.Measured, Assert.Single(measurements.Measurements).Outcome);
    }

    [Fact(DisplayName = "while a measurement runs it is told as in hand, and a second look does not start another")]
    public async Task ASecondLookDoesNotStartAnother()
    {
        List<EncodeQualityLook> meanwhile = [];
        List<EncodeQualityCase?> told = [];
        int before = 0;
        programme.WhenRunning = _ =>
        {
            if (meanwhile.Count > 0)
            {
                return;
            }

            before = programme.Ran.Count;
            told.Add(inHand.Measuring);
            meanwhile.Add(Round().LookAsync(Cancel).GetAwaiter().GetResult());
            before = programme.Ran.Count - before;
        };

        await Round().LookAsync(Cancel);

        Assert.Equal([EncodeQualityLook.AnotherIsMeasuring], meanwhile);
        Assert.Equal([OnTheCard], told);
        Assert.Equal(0, before);
        Assert.Single(measurements.Measurements);
    }

    [Fact(DisplayName = "what the processor encodes is never measured")]
    public async Task WhatTheProcessorEncodesIsNeverMeasured()
    {
        prefer = EncodeEncoder.Software;
        machine.Can = MachineCapabilities.Of(CardStanding.NodeMissing, [Faculty.EncodeH264OnTheProcessor], string.Empty);

        EncodeQualityLook look = await Round().LookAsync(Cancel);

        Assert.Equal(EncodeQualityLook.NothingIsDue, look);
        Assert.Empty(programme.Ran);
        Assert.Empty(measurements.Measurements);
    }

    [Fact(DisplayName = "a machine that holds no root for artefacts measures nothing, warns once however often it looks, and measures once a root is held")]
    public async Task AMachineThatHoldsNoRootMeasuresNothingAndWarnsOnce()
    {
        holdsARoot = false;

        EncodeQualityLook first = await Round().LookAsync(Cancel);
        EncodeQualityLook second = await Round().LookAsync(Cancel);
        int warnedWhileHindered = log.At(LogLevel.Warning).Count;
        holdsARoot = true;
        EncodeQualityLook held = await Round().LookAsync(Cancel);

        Assert.Equal([EncodeQualityLook.Hindered, EncodeQualityLook.Hindered, EncodeQualityLook.Written], [first, second, held]);
        Assert.Equal(1, warnedWhileHindered);
        Assert.Equal(nameof(EncodeQualityReason.OutputRootNotHeld), Assert.Single(log.At(LogLevel.Warning)).Only("Reason"));
        Assert.Equal(EncodeQualityOutcome.Measured, Assert.Single(measurements.Measurements).Outcome);
    }

    [Fact(DisplayName = "having no sample is written down once, looked for again at every look, and measured once a recording is there")]
    public async Task HavingNoSampleIsWrittenDownOnce()
    {
        EncodeQualitySource source = Assert.IsType<EncodeQualitySource>(samples.Source);
        samples.Source = null;

        EncodeQualityLook first = await Round().LookAsync(Cancel);
        EncodeQualityLook second = await Round().LookAsync(Cancel);
        samples.Source = source;
        EncodeQualityLook third = await Round().LookAsync(Cancel);

        Assert.Equal([EncodeQualityLook.Written, EncodeQualityLook.StillNoSample, EncodeQualityLook.Written], [first, second, third]);
        Assert.Equal(
            [EncodeQualityOutcome.NoSample, EncodeQualityOutcome.Measured],
            measurements.Measurements.Select(each => each.Outcome));
        Assert.Equal(3, samples.Asked);
    }

    [Fact(DisplayName = "a failure is written down with its reason, touches no profile, and is tried again only a day later")]
    public async Task AFailureIsTriedAgainADayLater()
    {
        programme.Instead = arguments => arguments.Contains("hevc_nvenc") ? new QualityProgrammeSaid(1, "no capable devices found", TimeSpan.Zero) : null;

        EncodeQualityLook first = await Round().LookAsync(Cancel);
        clock.Turn(TimeSpan.FromHours(23));
        EncodeQualityLook sameDay = await Round().LookAsync(Cancel);
        clock.Turn(TimeSpan.FromHours(1));
        programme.Instead = null;
        EncodeQualityLook nextDay = await Round().LookAsync(Cancel);

        Assert.Equal([EncodeQualityLook.Written, EncodeQualityLook.NothingIsDue, EncodeQualityLook.Written], [first, sameDay, nextDay]);
        Assert.Equal(
            [EncodeQualityOutcome.Failed, EncodeQualityOutcome.Measured],
            measurements.Measurements.Select(each => each.Outcome));
        Assert.Equal(EncodeQualityReason.ProgrammeFailed, measurements.Measurements[0].Reason);
        Assert.Contains(log.At(LogLevel.Warning), line => line.Text.Contains("no capable devices found", StringComparison.Ordinal));
        Assert.Single(profiles.Profiles);
    }

    [Fact(DisplayName = "a look stopped part way writes no result, leaves no file and nothing in hand, and the next look measures from the start")]
    public async Task ALookStoppedPartWayWritesNothing()
    {
        using var stopping = new CancellationTokenSource();
        programme.WhenRunning = arguments =>
        {
            if (arguments.Contains("hevc_nvenc"))
            {
                stopping.Cancel();
            }
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Round().LookAsync(stopping.Token));

        Assert.Empty(measurements.Measurements);
        Assert.Empty(profiles.Profiles);
        Assert.Null(inHand.Measuring);
        Assert.Empty(Directory.EnumerateFiles(shelf.Root));

        programme.WhenRunning = null;

        Assert.Equal(EncodeQualityLook.Written, await Round().LookAsync(Cancel));
    }

    [Fact(DisplayName = "a programme of another version is another case, and is measured afresh")]
    public async Task AProgrammeOfAnotherVersionIsMeasuredAfresh()
    {
        await Round().LookAsync(Cancel);
        programme.Named = "7.0";

        EncodeQualityLook look = await Round().LookAsync(Cancel);

        Assert.Equal(EncodeQualityLook.Written, look);
        Assert.Equal(["6.1", "7.0"], measurements.Measurements.Select(each => each.FfmpegVersion));
    }

    [Fact(DisplayName = "while the version of the programme cannot be read nothing is measured and nothing is written, a warning says so once, and the round after it can be read measures")]
    public async Task WhileTheVersionCannotBeReadNothingIsMeasured()
    {
        programme.Named = EncodeQualityCase.VersionUnread;

        EncodeQualityLook unread = await Round().LookAsync(Cancel);
        await Round().LookAsync(Cancel);
        int ranWhileUnread = programme.Ran.Count;
        int writtenWhileUnread = measurements.Measurements.Count;
        programme.Named = "6.1";

        EncodeQualityLook read = await Round().LookAsync(Cancel);

        Assert.Equal(EncodeQualityLook.Hindered, unread);
        Assert.Equal(nameof(EncodeQualityReason.ProgrammeVersionUnread), Assert.Single(log.At(LogLevel.Warning)).Only("Reason"));
        Assert.Equal(0, ranWhileUnread);
        Assert.Equal(0, writtenWhileUnread);
        Assert.Equal(EncodeQualityLook.Written, read);
        Assert.Equal(["6.1"], measurements.Measurements.Select(each => each.FfmpegVersion));
    }

    private void Hold(EncodeJobStatus? status)
    {
        if (status is not { } standing)
        {
            return;
        }

        EncodeJob job = EncodeJob.Queue(
            EncodeJobId.New(),
            RecordingId.New(),
            EncodeProfileId.New(),
            EncodeDestinationId.New(),
            Encodes,
            Noon.UtcDateTime.AddMinutes(-30));

        if (standing is not EncodeJobStatus.Queued)
        {
            job.Start(Noon.UtcDateTime.AddMinutes(-29));
        }

        if (standing is EncodeJobStatus.Completed)
        {
            job.Name(EncodeFileName.Artefact(job.RecordingId, job.ProfileId));
            job.Complete(Noon.UtcDateTime.AddMinutes(-1));
        }

        if (standing is EncodeJobStatus.Failed)
        {
            job.Fail(EncodeFailure.SourceMissing, "the recording file is not where the ledger says", Noon.UtcDateTime.AddMinutes(-1));
        }

        if (standing is EncodeJobStatus.Cancelled)
        {
            job.Cancel(Noon.UtcDateTime.AddMinutes(-1));
        }

        jobs.Jobs.Add(job);
    }

    private EncodeSettings Settings()
        => new() { OutputRoots = holdsARoot ? [new StorageRootPath(Encodes, shelf.Root)] : [], Prefer = prefer };

    private EncodePlaces Places() => new(new OutputRootMounts(new IntegritySettings()), Settings());

    private EncodeSetDomainService Sets() => new(rows, profiles, destinations, measurements, new UnguardedWrites());

    private EncodeQualityDomainService Quality() => new(measurements, clock);

    private EncodeSetGroundReader Grounds()
        => new(machine, new MachineSettings { Cores = 8, Card = CardKind.Nvenc }, Places(), Settings(), programme);

    private EncodeQualityRound Round()
        => new(
            Sets(),
            Quality(),
            Grounds(),
            new HeldBusyness(() => busy),
            jobs,
            new EncodeQualityMeasurer(
                samples,
                programme,
                new EncodeQualityRoom(Places(), NullLogger<EncodeQualityRoom>.Instance),
                new StandingEncodeAutoRun(),
                new MachineSettings { Cores = 8, Card = CardKind.Nvenc },
                clock,
                log.For<EncodeQualityMeasurer>()),
            inHand,
            clock,
            log.For<EncodeQualityRound>());
}
