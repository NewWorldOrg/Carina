using Carina.Domain.Encodings;
using Carina.Domain.Recordings;
using Carina.Domain.Tests.Unit.Recordings;
using Carina.TestSupport;

namespace Carina.Domain.Tests.Unit.Encodings;

[Trait("Category", "Unit")]
public sealed class EncodeQueueDomainServiceTests
{
    private static readonly CancellationToken Cancel = CancellationToken.None;

    private static readonly DateTime At = new(2026, 11, 12, 3, 0, 0, DateTimeKind.Utc);

    private readonly HeldEncodeJobs jobs = new();

    private readonly HeldRecordings recordings = new();

    private readonly EncodeProfile profile;

    private readonly EncodeDestination destination;

    private readonly Recording recording;

    public EncodeQueueDomainServiceTests()
    {
        profile = Profile();
        destination = Destination(profile.Id);
        recording = Ended(RecordingOutcome.Complete);
        recordings.Recordings.Add(recording);
    }

    private EncodeQueueDomainService Service => new(jobs, recordings);

    private EncodeSetRows Rows => new(profile, destination);

    [Fact(DisplayName = "a recording that has ended is queued with the profile and the destination it is handed, to the destination's output root")]
    public async Task ARecordingIsQueuedWithTheDestinationsOwnProfile()
    {
        Queueing queueing = await QueueAsync(Asked());

        Assert.Null(queueing.Refusal);
        EncodeJob queued = Assert.IsType<EncodeJob>(queueing.Job);
        Assert.Equal(recording.Id, queued.RecordingId);
        Assert.Equal(profile.Id, queued.ProfileId);
        Assert.Equal(destination.Id, queued.DestinationId);
        Assert.Equal(destination.OutputRoot, queued.OutputRoot);
        Assert.Equal(EncodeJobStatus.Queued, queued.Status);
        Assert.Equal(At, queued.QueuedAt);
        Assert.False(queued.MakesItAgain);
        Assert.Empty(jobs.Jobs);
    }

    [Fact(DisplayName = "BR-ED2-001: a recording asked to be made again is queued as a job that makes it again, beside the artefact it has")]
    public async Task ARecordingAskedToBeMadeAgainIsQueuedAsSuch()
    {
        jobs.Jobs.Add(Completed(recording.Id));

        Queueing queueing = await QueueAsync(Asked(makeItAgain: true));

        Assert.True(Assert.IsType<EncodeJob>(queueing.Job).MakesItAgain);
    }

    [Fact(DisplayName = "a recording the ledger does not hold is refused")]
    public async Task AnUnheldRecordingIsRefused()
    {
        recordings.Recordings.Clear();

        Queueing queueing = await QueueAsync(Asked());

        Assert.Equal(EncodeQueueRefusal.NoSuchRecording, queueing.Refusal);
    }

    [Fact(DisplayName = "a recording still being written is refused")]
    public async Task ARecordingStillBeingWrittenIsRefused()
    {
        recordings.Recordings.Clear();
        recordings.Recordings.Add(Begun(recording.Id));

        Queueing queueing = await QueueAsync(Asked());

        Assert.Equal(EncodeQueueRefusal.RecordingStillBeingWritten, queueing.Refusal);
    }

    [Fact(DisplayName = "BR-ED2-004: a recording that failed has nothing to encode")]
    public async Task ARecordingThatFailedIsRefused()
    {
        recordings.Recordings.Clear();
        recordings.Recordings.Add(Ended(RecordingOutcome.Failed, recording.Id));

        Queueing queueing = await QueueAsync(Asked());

        Assert.Equal(EncodeQueueRefusal.RecordingFailed, queueing.Refusal);
    }

    [Fact(DisplayName = "a recording with a job waiting or running is not queued twice, and that job is handed back, whether or not it is asked to be made again")]
    public async Task ARecordingWithAJobUnderWayIsNotQueuedTwice()
    {
        EncodeJob waiting = Queued(recording.Id);
        jobs.Jobs.Add(waiting);

        Queueing queueing = await QueueAsync(Asked());
        Queueing again = await QueueAsync(Asked(makeItAgain: true));

        Assert.Equal(EncodeQueueRefusal.AlreadyInTheQueue, queueing.Refusal);
        Assert.Same(waiting, queueing.Earlier);
        Assert.Equal(EncodeQueueRefusal.AlreadyInTheQueue, again.Refusal);
    }

    [Fact(DisplayName = "BR-ED2-001: a recording with a completed job, whatever its profile, is refused unless asked to be made again, naming the latest one")]
    public async Task ARecordingWithAnArtefactIsRefused()
    {
        EncodeJob older = Completed(recording.Id);
        EncodeJob latest = Completed(recording.Id);
        jobs.Jobs.AddRange([older, latest]);

        Queueing queueing = await QueueAsync(Asked());

        Assert.Equal(EncodeQueueRefusal.AlreadyEncoded, queueing.Refusal);
        Assert.Same(latest, queueing.Earlier);
    }

    [Fact(DisplayName = "a recording whose earlier jobs failed or were called off is queued again")]
    public async Task ARecordingWhoseJobsDidNotCompleteIsQueued()
    {
        EncodeJob calledOff = Queued(recording.Id);
        calledOff.Cancel(At.AddHours(-1));
        jobs.Jobs.Add(calledOff);

        Queueing queueing = await QueueAsync(Asked());

        Assert.NotNull(queueing.Job);
    }

    [Fact(DisplayName = "a recording is admitted before anything says what it is encoded with, and a refused one is never queued")]
    public async Task ARefusedRecordingIsNeverQueued()
    {
        recordings.Recordings.Clear();

        EncodeQueueing refused = await Service.AdmitAsync(Asked(), Cancel);

        Assert.Equal(EncodeQueueRefusal.NoSuchRecording, refused.Refusal);
        Assert.Throws<ArgumentException>(() => EncodeQueueDomainService.Queue(Asked(), refused, Rows, At));
    }

    [Fact(DisplayName = "a job is queued for the recording that was admitted, not for another")]
    public async Task AJobIsQueuedForTheRecordingThatWasAdmitted()
    {
        EncodeQueueing admitted = await Service.AdmitAsync(Asked(), Cancel);

        Assert.Equal(recording.Id, admitted.Recording?.Id);
        Assert.Throws<ArgumentException>(
            () => EncodeQueueDomainService.Queue(new EncodeJobAsked(RecordingId.New(), false), admitted, Rows, At));
    }

    private async Task<Queueing> QueueAsync(EncodeJobAsked asked)
    {
        EncodeQueueing admitted = await Service.AdmitAsync(asked, Cancel);

        return new Queueing(
            admitted.Refusal,
            admitted.Refusal is null ? EncodeQueueDomainService.Queue(asked, admitted, Rows, At) : null,
            admitted.Earlier);
    }

    private EncodeJobAsked Asked(bool makeItAgain = false)
        => new(recording.Id, makeItAgain);

    private EncodeJob Queued(RecordingId id)
        => EncodeJob.Queue(EncodeJobId.New(), id, profile.Id, destination.Id, destination.OutputRoot, At.AddHours(-2));

    private EncodeJob Completed(RecordingId id)
    {
        EncodeJob job = EncodeJob.Queue(EncodeJobId.New(), id, EncodeProfileId.New(), destination.Id, destination.OutputRoot, At.AddHours(-2));
        job.Start(At.AddHours(-2));
        job.Name(EncodeFileName.Artefact(id, job.ProfileId));
        job.Complete(At.AddHours(-1));

        return job;
    }

    private static EncodeProfile Profile()
        => EncodeProfile.Define(
            EncodeProfileId.New(),
            new EncodeLabel("Standard"),
            EncodeCodec.H264,
            EncodeResolution.AsSource,
            Deinterlace.Leave,
            new ConstantRateFactor(22),
            new ConstantQuantiser(24),
            At.AddDays(-10));

    private static EncodeDestination Destination(EncodeProfileId profile)
        => EncodeDestination.Define(
            EncodeDestinationId.New(),
            new EncodeLabel("Shelf"),
            new OutputRoot("shelf"),
            profile,
            At.AddDays(-10));

    private static Recording Ended(RecordingOutcome outcome, RecordingId? id = null)
    {
        Recording started = RecordingFactory.Started(id);

        if (outcome is RecordingOutcome.Complete)
        {
            started.Abort(RecordingFactory.Now.AddHours(1));
        }
        else
        {
            started.Note(RecordingFactory.Fault());
        }

        started.Settle(outcome, outcome is RecordingOutcome.Failed ? 0 : 1_000_000, RecordingFactory.Now.AddHours(1));

        return started;
    }

    private static Recording Begun(RecordingId id) => RecordingFactory.Started(id);

    private sealed record Queueing(EncodeQueueRefusal? Refusal, EncodeJob? Job, EncodeJob? Earlier);
}
