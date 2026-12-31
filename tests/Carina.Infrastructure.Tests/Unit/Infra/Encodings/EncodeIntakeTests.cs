using Carina.Domain.Base;
using Carina.Domain.Channels;
using Carina.Domain.Encodings;
using Carina.Domain.Integrity;
using Carina.Domain.Machines;
using Carina.Domain.Programmes;
using Carina.Domain.Recordings;
using Carina.Domain.Reservations;
using Carina.Infrastructure.Encodings;
using Carina.Infrastructure.Logs;
using Carina.Infrastructure.Recordings;
using Carina.Infrastructure.Tests.Fixtures.Encodings;
using Carina.Infrastructure.Tests.Fixtures.Thumbnails;
using Carina.TestSupport;

using Puppis.Contracts;

using LogLevel = Microsoft.Extensions.Logging.LogLevel;

namespace Carina.Infrastructure.Tests.Unit.Infra.Encodings;

[Trait("Category", "Unit")]
public sealed class EncodeIntakeTests
{
    private static readonly CancellationToken Cancel = CancellationToken.None;

    private static readonly DateTime Began = new(2026, 9, 4, 3, 0, 0, DateTimeKind.Utc);

    private static readonly DateTime Now = new(2026, 9, 4, 5, 0, 0, DateTimeKind.Utc);

    [Fact(DisplayName = "a recording that has ended is put in the queue without anyone asking")]
    public async Task ARecordingThatHasEndedIsPutInTheQueueWithoutAnyoneAsking()
    {
        var machine = new Machine();
        Recording ended = machine.Recorded(RecordingOutcome.Complete);

        EncodeIntake took = await machine.Round().TakeAsync(Cancel);

        Assert.Equal(1, took.Queued);
        Assert.Equal(EncodeUnaskedStanding.Settled, took.Standing);
        EncodeJob queued = Assert.Single(machine.Jobs.Jobs);
        Assert.Equal(ended.Id, queued.RecordingId);
        Assert.Equal(machine.Profile.Id, queued.ProfileId);
        Assert.Equal(machine.Destination.Id, queued.DestinationId);
        Assert.Equal(machine.Destination.OutputRoot, queued.OutputRoot);
        Assert.Equal(EncodeJobStatus.Queued, queued.Status);
        Assert.Equal(Now, queued.QueuedAt);
    }

    [Fact(DisplayName = "with the auto-run turned off in the ledger, a recording that ended is left where it is")]
    public async Task WithTheAutoRunTurnedOffARecordingThatEndedIsLeftWhereItIs()
    {
        var machine = new Machine();
        machine.Recorded(RecordingOutcome.Complete);
        machine.AutoRun.Standing = new EncodeAutoRunStanding(false, 2, true, Now);

        EncodeIntake took = await machine.Round().TakeAsync(Cancel);

        Assert.False(took.Automatically);
        Assert.Equal(0, took.Queued);
        Assert.Equal(0, took.Waiting);
        Assert.Empty(machine.Jobs.Jobs);
        Assert.Empty(machine.Events.Signalled);
    }

    [Fact(DisplayName = "turning the auto-run back on takes hold at the next look, without a restart")]
    public async Task TurningTheAutoRunBackOnTakesHoldAtTheNextLook()
    {
        var machine = new Machine();
        machine.Recorded(RecordingOutcome.Complete);
        machine.AutoRun.Standing = new EncodeAutoRunStanding(false, 2, true, Now);
        await machine.Round().TakeAsync(Cancel);

        machine.AutoRun.Standing = new EncodeAutoRunStanding(true, 2, true, Now);
        EncodeIntake took = await machine.Round().TakeAsync(Cancel);

        Assert.True(took.Automatically);
        Assert.Equal(1, took.Queued);
        Assert.Single(machine.Jobs.Jobs);
    }

    [Fact(DisplayName = "a recording whose reservation asked for no encode is never queued, though it ended with a file like any other")]
    public async Task ARecordingThatAskedForNoEncodeIsNeverQueued()
    {
        var machine = new Machine();
        Recording unasked = machine.Recorded(RecordingOutcome.Complete, encode: false);

        EncodeIntake took = await machine.Round().TakeAsync(Cancel);

        Assert.Equal(0, took.Queued);
        Assert.Equal(0, took.Waiting);
        Assert.Equal(EncodeUnaskedStanding.Settled, took.Standing);
        Assert.Equal(RecordingOutcome.Complete, unasked.Outcome);
        Assert.Empty(machine.Jobs.Jobs);
        Assert.Empty(machine.Events.Signalled);
    }

    [Fact(DisplayName = "one recording asking for no encode leaves the ones beside it queued")]
    public async Task ARecordingThatAskedForNoEncodeLeavesTheOnesBesideItQueued()
    {
        var machine = new Machine();
        machine.Recorded(RecordingOutcome.Complete, encode: false);
        Recording asked = machine.Recorded(RecordingOutcome.Complete, Began.AddMinutes(1));

        EncodeIntake took = await machine.Round().TakeAsync(Cancel);

        Assert.Equal(1, took.Queued);
        Assert.Equal(asked.Id, Assert.Single(machine.Jobs.Jobs).RecordingId);
    }

    [Fact]
    public async Task ARecordingWhoseDeletionLeftFilesBehindIsNeverQueued()
    {
        var machine = new Machine();
        Recording halfGone = machine.Recorded(RecordingOutcome.Complete);
        halfGone.Erased(RecordingErasure.Refused(ErasureFault.FileLeftBehind, "the file could not be removed", 1), Now);

        EncodeIntake took = await machine.Round().TakeAsync(Cancel);

        Assert.Equal(0, took.Queued);
        Assert.Empty(machine.Jobs.Jobs);
    }

    [Fact(DisplayName = "a recording that failed has nothing to encode and is never queued")]
    public async Task ARecordingThatFailedIsNeverQueued()
    {
        var machine = new Machine();
        machine.Recorded(RecordingOutcome.Failed);

        EncodeIntake took = await machine.Round().TakeAsync(Cancel);

        Assert.Equal(0, took.Queued);
        Assert.Empty(machine.Jobs.Jobs);
    }

    [Fact(DisplayName = "a recording cut short is queued like any other, and what says it was cut short is the recording")]
    public async Task ARecordingCutShortIsQueuedLikeAnyOther()
    {
        var machine = new Machine();
        Recording cutShort = machine.Recorded(RecordingOutcome.Truncated);

        EncodeIntake took = await machine.Round().TakeAsync(Cancel);

        Assert.Equal(1, took.Queued);
        Assert.Equal(cutShort.Id, Assert.Single(machine.Jobs.Jobs).RecordingId);
        Assert.Equal(RecordingOutcome.Truncated, cutShort.Outcome);
    }

    [Fact(DisplayName = "a recording still being written is not queued until it has ended")]
    public async Task ARecordingStillBeingWrittenIsNotQueued()
    {
        var machine = new Machine();
        machine.StillWriting();

        EncodeIntake took = await machine.Round().TakeAsync(Cancel);

        Assert.Equal(0, took.Queued);
        Assert.Empty(machine.Jobs.Jobs);
    }

    [Theory(DisplayName = "a recording the ledger already holds a job for is not queued a second time, whatever became of that job")]
    [InlineData(EncodeJobStatus.Queued)]
    [InlineData(EncodeJobStatus.Running)]
    [InlineData(EncodeJobStatus.Completed)]
    [InlineData(EncodeJobStatus.Failed)]
    [InlineData(EncodeJobStatus.Cancelled)]
    public async Task ARecordingThatAlreadyHasAJobIsNotQueuedASecondTime(EncodeJobStatus status)
    {
        var machine = new Machine();
        Recording ended = machine.Recorded(RecordingOutcome.Complete);
        machine.Jobs.Jobs.Add(Job(ended.Id, machine.Profile.Id, machine.Destination, status));

        EncodeIntake took = await machine.Round().TakeAsync(Cancel);

        Assert.Equal(0, took.Queued);
        Assert.Single(machine.Jobs.Jobs);
    }

    [Fact(DisplayName = "a second look over a queue this one filled adds nothing")]
    public async Task ASecondLookOverAQueueThisOneFilledAddsNothing()
    {
        var machine = new Machine();
        machine.Recorded(RecordingOutcome.Complete);
        machine.Recorded(RecordingOutcome.Complete);

        EncodeIntake first = await machine.Round().TakeAsync(Cancel);
        EncodeIntake second = await machine.Round().TakeAsync(Cancel);

        Assert.Equal(2, first.Queued);
        Assert.Equal(0, second.Queued);
        Assert.Equal(2, machine.Jobs.Jobs.Count);
    }

    [Fact(DisplayName = "a machine that cannot settle where an artefact goes queues nothing and says what is missing")]
    public async Task AMachineThatCannotSettleWhereAnArtefactGoesQueuesNothing()
    {
        var machine = new Machine();
        machine.Recorded(RecordingOutcome.Complete);
        machine.HoldsNoRoot();

        EncodeIntake took = await machine.Round().TakeAsync(Cancel);

        Assert.Equal(0, took.Queued);
        Assert.Equal(EncodeUnaskedStanding.NothingIsDefined, took.Standing);
        Assert.Empty(machine.Jobs.Jobs);
    }

    [Fact(DisplayName = "a machine offering more than one destination queues to the newest and retires the other")]
    public async Task AMachineOfferingMoreThanOneDestinationQueuesToTheNewest()
    {
        var machine = new Machine();
        machine.Recorded(RecordingOutcome.Complete);
        EncodeDestination newer = EncodeDestination.Define(
            new EncodeDestinationId(Guid.NewGuid()),
            new EncodeLabel("Another shelf"),
            new OutputRoot("elsewhere"),
            machine.Profile.Id,
            Began.AddMinutes(1));
        machine.Destinations.Destinations.Add(newer);

        EncodeIntake took = await machine.Round().TakeAsync(Cancel);

        EncodeJob queued = Assert.Single(machine.Jobs.Jobs);
        Assert.Equal(1, took.Queued);
        Assert.Equal(newer.Id, queued.DestinationId);
        Assert.Equal(machine.Profile.Id, queued.ProfileId);
        Assert.Equal(Now, machine.Destination.RetiredAt);
        Assert.False(newer.IsRetired);
    }

    [Fact(DisplayName = "a destination that names a root this process no longer holds queues nothing, and is neither followed nor retired")]
    public async Task ADestinationThatNamesARootNoLongerHeldQueuesNothing()
    {
        var machine = new Machine();
        machine.Recorded(RecordingOutcome.Complete);
        EncodeDestination gone = EncodeDestination.Define(
            new EncodeDestinationId(Guid.NewGuid()),
            new EncodeLabel("A shelf taken away"),
            new OutputRoot("gone"),
            machine.Profile.Id,
            Began.AddMinutes(1));
        machine.Destinations.Destinations.Add(gone);

        EncodeIntake took = await machine.Round().TakeAsync(Cancel);

        Assert.Empty(machine.Jobs.Jobs);
        Assert.Equal(EncodeUnaskedStanding.NothingIsDefined, took.Standing);
        Assert.False(gone.IsRetired);
        Assert.False(machine.Destination.IsRetired);
    }

    [Fact(DisplayName = "a machine with no profile and no destination writes the ones its settings say and queues with them")]
    public async Task AMachineWithNoRowsWritesTheOnesItsSettingsSay()
    {
        var machine = new Machine();
        Recording recording = machine.Recorded(RecordingOutcome.Complete);
        machine.Destinations.Destinations.Clear();
        machine.Profiles.Profiles.Clear();

        EncodeIntake took = await machine.Round().TakeAsync(Cancel);

        EncodeProfile profile = Assert.Single(machine.Profiles.Profiles);
        EncodeDestination destination = Assert.Single(machine.Destinations.Destinations);
        EncodeJob queued = Assert.Single(machine.Jobs.Jobs);
        Assert.Equal(1, took.Queued);
        Assert.Equal((recording.Id, profile.Id, destination.Id), (queued.RecordingId, queued.ProfileId, queued.DestinationId));
        Assert.Equal(new OutputRoot("encodes"), queued.OutputRoot);
        Assert.Equal(EncodeCodec.H264, profile.Codec);
    }

    [Fact(DisplayName = "a set changed between two looks queues the later recording with the profile written for the change")]
    public async Task ASetChangedBetweenTwoLooksQueuesWithTheProfileWrittenForTheChange()
    {
        var machine = new Machine();
        machine.Recorded(RecordingOutcome.Complete);
        await machine.Round().TakeAsync(Cancel);
        await machine.Rows.SaveAsync(
            EncodeAutoRun.Settled(true, 2, new EncodeSetChosen(null, null, EncodeResolution.Hd, null, null), Now),
            Cancel);
        Recording later = machine.Recorded(RecordingOutcome.Complete, Began.AddHours(1));

        await machine.Round().TakeAsync(Cancel);

        EncodeJob queued = Assert.Single(machine.Jobs.Jobs, job => job.RecordingId.Equals(later.Id));
        EncodeProfile written = Assert.Single(machine.Profiles.Profiles, profile => !profile.IsRetired);
        Assert.Equal(written.Id, queued.ProfileId);
        Assert.Equal(EncodeResolution.Hd, written.Resolution);
        Assert.True(machine.Profile.IsRetired);
    }

    [Fact(DisplayName = "a machine that cannot settle where an artefact goes warns once, says so only at debug while nothing changes, warns again when more recordings wait, and says once that it is over")]
    public async Task AMachineThatCannotSettleWarnsOnceWhileNothingChanges()
    {
        var machine = new Machine();
        machine.Recorded(RecordingOutcome.Complete);
        machine.HoldsNoRoot();

        await machine.Round().TakeAsync(Cancel);
        await machine.Round().TakeAsync(Cancel);
        await machine.Round().TakeAsync(Cancel);
        machine.Recorded(RecordingOutcome.Complete, Began.AddHours(1));
        await machine.Round().TakeAsync(Cancel);

        HeardLine[] unsettled = [.. machine.Log.Saying("cannot settle where an artefact goes")];
        Assert.Equal([LogLevel.Warning, LogLevel.Debug, LogLevel.Debug, LogLevel.Warning], unsettled.Select(line => line.Level));
        Assert.Equal([1, 1, 1, 2], unsettled.Select(line => line.Value("Waiting")));
        Assert.Equal(EncodeUnaskedStanding.NothingIsDefined, unsettled[0].Value("Standing"));
        Assert.Empty(machine.Log.Saying("No recording waits any more"));

        machine.HoldsItsRootAgain();
        await machine.Round().TakeAsync(Cancel);
        await machine.Round().TakeAsync(Cancel);

        HeardLine over = Assert.Single(machine.Log.Saying("No recording waits any more"));
        Assert.Equal(LogLevel.Information, over.Level);
    }

    [Fact(DisplayName = "a machine that never failed to settle says nothing about that being over")]
    public async Task AMachineThatNeverFailedToSettleSaysNothingAboutThatBeingOver()
    {
        var machine = new Machine();
        machine.Recorded(RecordingOutcome.Complete);

        await machine.Round().TakeAsync(Cancel);
        await machine.Round().TakeAsync(Cancel);

        Assert.Empty(machine.Log.Saying("No recording waits any more"));
    }

    [Fact(DisplayName = "each recording queued without being asked for is told with its job and its recording")]
    public async Task EachRecordingQueuedWithoutBeingAskedForIsToldWithItsJobAndRecording()
    {
        var machine = new Machine();
        Recording first = machine.Recorded(RecordingOutcome.Complete);
        Recording second = machine.Recorded(RecordingOutcome.Complete, Began.AddHours(1));

        await machine.Round().TakeAsync(Cancel);

        HeardLine[] queued = [.. machine.Log.Saying("was queued for recording")];
        Assert.Equal(2, queued.Length);
        Assert.All(queued, line => Assert.Equal(LogLevel.Information, line.Level));
        Assert.Equal(
            machine.Jobs.Jobs.Select(job => (job.Id.Wire, job.RecordingId.Wire)).Order(),
            queued.Select(line => (line.Only("Job"), line.Only("Recording"))).Order());
        Assert.Contains(first.Id.Wire, queued.Select(line => line.Only("Recording")));
        Assert.Contains(second.Id.Wire, queued.Select(line => line.Only("Recording")));
        Assert.DoesNotContain(machine.Log.Lines, line => line.Level >= LogLevel.Information && line.Text.Contains("recording(s) that had ended were put", StringComparison.Ordinal));
    }

    [Fact(DisplayName = "a machine that could not settle a destination queues what it passed over once it can")]
    public async Task AMachineThatCouldNotSettleADestinationQueuesWhatItPassedOverOnceItCan()
    {
        var machine = new Machine();
        machine.Recorded(RecordingOutcome.Complete);
        machine.HoldsNoRoot();

        EncodeIntake passed = await machine.Round().TakeAsync(Cancel);
        machine.HoldsItsRootAgain();
        EncodeIntake took = await machine.Round().TakeAsync(Cancel);

        Assert.Equal(0, passed.Queued);
        Assert.Equal(1, took.Queued);
    }

    [Fact(DisplayName = "more recordings than one look reads are queued a look at a time, and every one of them ends up in the queue")]
    public async Task MoreRecordingsThanOneLookReadsAreQueuedALookAtATime()
    {
        var machine = new Machine();

        for (int made = 0; made < EncodeIntakeRound.PerLook + 7; made++)
        {
            machine.Recorded(RecordingOutcome.Complete, Began.AddMinutes(made));
        }

        EncodeIntake first = await machine.Round().TakeAsync(Cancel);
        EncodeIntake second = await machine.Round().TakeAsync(Cancel);
        EncodeIntake third = await machine.Round().TakeAsync(Cancel);

        Assert.Equal(EncodeIntakeRound.PerLook, first.Queued);
        Assert.Equal(7, second.Queued);
        Assert.Equal(0, third.Queued);
        Assert.Equal(EncodeIntakeRound.PerLook + 7, machine.Jobs.Jobs.Count);
        Assert.Equal(machine.Jobs.Jobs.Count, machine.Jobs.Jobs.Select(job => job.RecordingId).Distinct().Count());
    }

    [Fact(DisplayName = "A look that queued something tells the screens the jobs moved")]
    public async Task ALookThatQueuedSomethingTellsTheScreensTheJobsMoved()
    {
        var machine = new Machine();
        machine.Recorded(RecordingOutcome.Complete);

        await machine.Round().TakeAsync(Cancel);

        Assert.Equal([AppEventName.EncodeJobs], machine.Events.Signalled);
    }

    [Fact(DisplayName = "A look that queued nothing tells the screens nothing")]
    public async Task ALookThatQueuedNothingTellsTheScreensNothing()
    {
        var machine = new Machine();
        machine.Recorded(RecordingOutcome.Failed);

        await machine.Round().TakeAsync(Cancel);

        Assert.Empty(machine.Events.Signalled);
    }

    private static EncodeJob Job(
        RecordingId recording,
        EncodeProfileId profile,
        EncodeDestination destination,
        EncodeJobStatus status)
        => EncodeJob.Rehydrate(
            EncodeJobId.New(),
            recording,
            profile,
            destination.Id,
            destination.OutputRoot,
            status,
            EncodeJob.FirstAttempt,
            Began,
            status is EncodeJobStatus.Queued ? null : Began.AddMinutes(1),
            status is EncodeJobStatus.Queued or EncodeJobStatus.Running ? null : Began.AddMinutes(2),
            status is EncodeJobStatus.Failed
                ? new EncodeFailureDetail(EncodeFailure.SourceMissing, "the file was not where the ledger said", Began.AddMinutes(2))
                : null,
            status is EncodeJobStatus.Completed ? EncodeFileName.Artefact(recording, profile) : null,
            null,
            null,
            null,
            null,
            null);

    private sealed class Machine
    {
        public Machine()
        {
            Profile = EncodeProfile.Define(
                EncodeProfileId.New(),
                new EncodeLabel("Standard"),
                EncodeCodec.H264,
                EncodeResolution.AsSource,
                Deinterlace.Leave,
                new ConstantRateFactor(22),
                new ConstantQuantiser(24),
                Began);
            Destination = EncodeDestination.Define(
                new EncodeDestinationId(Guid.NewGuid()),
                new EncodeLabel("Shelf"),
                new OutputRoot("encodes"),
                Profile.Id,
                Began);
            Profiles.Profiles.Add(Profile);
            Destinations.Destinations.Add(Destination);
        }

        public EncodeProfile Profile { get; }

        public EncodeDestination Destination { get; }

        public HeldRecordings Recordings { get; } = new();

        public HeldEncodeJobs Jobs { get; } = new();

        public HeldEncodeDestinations Destinations { get; } = new();

        public HeldEncodeProfiles Profiles { get; } = new();

        public SilentEvents Events { get; } = new();

        public StandingEncodeAutoRun AutoRun { get; } = new();

        public HeldEncodeAutoRun Rows { get; } = new();

        public TroublesAlreadyTold Told { get; } = new();

        private EncodeSettings Holding { get; set; } = WithARoot;

        private static EncodeSettings WithARoot
            => new()
            {
                OutputRoots =
                [
                    new StorageRootPath(new OutputRoot("encodes"), "/srv/encodes"),
                    new StorageRootPath(new OutputRoot("elsewhere"), "/srv/elsewhere"),
                ],
            };

        public void HoldsNoRoot()
        {
            Destinations.Destinations.Clear();
            Profiles.Profiles.Clear();
            Holding = new EncodeSettings();
        }

        public void HoldsItsRootAgain() => Holding = WithARoot;

        public HeardOf<EncodeIntakeRound> Log { get; } = new();

        public EncodeIntakeRound Round()
            => new(
                new HeldEncodeIntake(Recordings, Jobs),
                Jobs,
                new EncodeSetDomainService(Rows, Profiles, Destinations, new HeldEncodeQualityMeasurements(), new UnguardedWrites()),
                new EncodeSetGroundReader(new AskedMachine(), new MachineSettings(), new EncodePlaces(new OutputRootMounts(new IntegritySettings()), Holding)),
                AutoRun,
                Events,
                Told,
                new HandTurnedClock(new DateTimeOffset(Now)),
                Log);

        public Recording Recorded(RecordingOutcome outcome, DateTime? began = null, bool encode = true)
        {
            Recording recording = Written(began ?? Began, encode);
            recording.Abort((began ?? Began).AddMinutes(30));

            if (outcome is not RecordingOutcome.Complete)
            {
                recording.Note(new OutcomeDetail(
                    RecordingFault.ShortOfTheWindow,
                    null,
                    "the supply stopped before the window did",
                    (began ?? Began).AddMinutes(30)));
            }

            recording.Settle(
                outcome,
                outcome is RecordingOutcome.Failed ? 0 : 1_200_000,
                (began ?? Began).AddMinutes(30));

            return recording;
        }

        public Recording StillWriting() => Written(Began);

        private Recording Written(DateTime began, bool encode = true)
        {
            var id = RecordingId.New();
            Recording recording = Recording.Begin(
                id,
                null,
                new ProgrammeRef(new NetworkId(32741), new ServiceId(1064), new EventId(8981), began),
                new OutputRoot("primary"),
                RecordingFileName.For(id, ".ts"),
                began,
                began.AddMinutes(30),
                new ProgrammeSnapshot(
                    "A programme",
                    string.Empty,
                    string.Empty,
                    [],
                    began,
                    AudioMode.Undetermined,
                    ProgrammeSnapshot.SoundsUnannounced),
                null,
                BroadcastGroupRole.Standalone,
                began,
                new TunerDeviceId("synthetic-0"),
                encode);
            recording.Wrote(TimeSpan.FromMinutes(30));
            Recordings.Recordings.Add(recording);

            return recording;
        }
    }
}
