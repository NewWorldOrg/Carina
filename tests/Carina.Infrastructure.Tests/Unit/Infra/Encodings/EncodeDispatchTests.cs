using Carina.Domain.Encodings;
using Carina.Domain.Integrity;
using Carina.Domain.Machines;
using Carina.Domain.Recordings;
using Carina.Domain.Streaming;
using Carina.Infrastructure.Encodings;
using Carina.Infrastructure.Recordings;
using Carina.Infrastructure.Streaming;
using Carina.Infrastructure.Tests.Fixtures;
using Carina.Infrastructure.Tests.Fixtures.Encodings;
using Carina.Infrastructure.Tests.Fixtures.Integrity;
using Carina.Infrastructure.Tests.Fixtures.Thumbnails;
using Carina.TestSupport;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using Puppis.Contracts;

namespace Carina.Infrastructure.Tests.Unit.Infra.Encodings;

[Trait("Category", "Unit")]
public sealed class EncodeDispatchTests
{
    private static readonly CancellationToken Cancel = CancellationToken.None;

    private static readonly DateTime Now = new(2026, 9, 5, 4, 0, 0, DateTimeKind.Utc);

    private static readonly MachineCapabilities WithACard = MachineCapabilities.Of(
        CardStanding.Usable,
        [Faculty.EncodeH264OnTheCard, Faculty.EncodeH264OnTheProcessor],
        string.Empty);

    private static readonly EncodeSettings OnTheCard = new() { Prefer = EncodeEncoder.Vaapi, MostAttempts = 3 };

    [Fact(DisplayName = "when the process comes up, every job the ledger holds as running goes back to the queue or is given up, and nothing else is touched")]
    public async Task WhenTheProcessComesUpEveryRunningJobIsPutBackOrGivenUp()
    {
        var held = new HeldEncodeJobs();
        EncodeJob firstTime = Running(attempt: 1);
        EncodeJob lastTime = Running(attempt: 3);
        EncodeJob waiting = Waiting();
        held.Jobs.AddRange([firstTime, lastTime, waiting]);
        var settings = new EncodeSettings { MostAttempts = 3 };

        EncodeRestartReport report = await Dispatch(held, settings).RecoverAsync(Cancel);

        Assert.Equal(1, report.PutBack);
        Assert.Equal(1, report.GivenUp);
        Assert.Equal(EncodeJobStatus.Queued, firstTime.Status);
        Assert.Equal(2, firstTime.Attempt);
        Assert.Equal(Now, firstTime.QueuedAt);
        Assert.Equal(EncodeJobStatus.Failed, lastTime.Status);
        Assert.Equal(EncodeFailure.Interrupted, lastTime.Failure!.Failure);
        Assert.Equal(EncodeJobStatus.Queued, waiting.Status);
        Assert.Equal(EncodeJob.FirstAttempt, waiting.Attempt);
        Assert.Equal(
            [$"saved {firstTime.Id.Wire} Queued", $"saved {lastTime.Id.Wire} Failed"],
            held.Moves);
    }

    [Fact(DisplayName = "a look at an empty queue starts nothing and says so")]
    public async Task ALookAtAnEmptyQueueStartsNothing()
    {
        var held = new HeldEncodeJobs();

        EncodeLook look = await Dispatch(held, new EncodeSettings()).LookAsync(Cancel);

        Assert.Equal(EncodeClaimStanding.NothingWaiting, look.Standing);
        Assert.Null(look.Job);
        Assert.Null(look.Ended);
    }

    [Fact(DisplayName = "a job whose recording is on a disk that is not there stays waiting on its attempt while the job behind it is claimed, and is claimed once the disk is back")]
    public async Task AJobWhoseDiskIsNotThereStaysWaitingWhileTheJobBehindItIsClaimed()
    {
        using var room = new TempTree();
        using var disks = new TempTree();
        OutputRoot shelf = new("shelf-a-0a1b2c3d");
        HeldOutputRootMounts mounts = new();
        mounts.Hold(new StorageRootPath(EncodeHarness.Primary, room.Root), new StorageRootPath(shelf, disks.Under("shelf-a", "carina")));
        HeldEncodeJobs held = new();
        EncodeJob onTheShelf = Waiting();
        EncodeJob behind = EncodeJob.Queue(EncodeJobId.New(), RecordingId.New(), EncodeProfileId.New(), EncodeDestinationId.New(), EncodeHarness.Primary, EncodeHarness.Queued.AddMinutes(1));
        held.Jobs.AddRange([onTheShelf, behind]);
        held.SourceRoots[onTheShelf.RecordingId] = shelf;
        held.SourceRoots[behind.RecordingId] = EncodeHarness.Primary;
        EncodeDispatch dispatch = Dispatch(held, new EncodeSettings { MostAttempts = 3 }, mounts: mounts);

        EncodeLook whileAway = await dispatch.LookAsync(Cancel);
        (EncodeJobStatus Status, int Attempt, DateTime QueuedAt) passedOver = (onTheShelf.Status, onTheShelf.Attempt, onTheShelf.QueuedAt);
        disks.HoldingDirectory("shelf-a/carina");
        EncodeLook onceBack = await dispatch.LookAsync(Cancel);

        Assert.Equal((EncodeClaimStanding.Claimed, behind.Id), (whileAway.Standing, whileAway.Job));
        Assert.Equal((EncodeJobStatus.Queued, EncodeJob.FirstAttempt, EncodeHarness.Queued), passedOver);
        Assert.Equal((EncodeClaimStanding.Claimed, onTheShelf.Id), (onceBack.Standing, onceBack.Job));
    }

    [Fact(DisplayName = "a job whose recording is on a disk that does not answer stays waiting, and the job behind it, on a disk that does, is claimed")]
    public async Task AJobWhoseDiskDoesNotAnswerDoesNotKeepTheJobBehindItWaiting()
    {
        using var disks = new TempTree();
        OutputRoot shelf = new("shelf-a-0a1b2c3d");
        disks.HoldingDirectory("primary").HoldingDirectory("shelf-a");
        HeldOutputRootMounts mounts = new();
        mounts.Hold(
            new StorageRootPath(EncodeHarness.Primary, disks.Under("primary")),
            new StorageRootPath(shelf, disks.Under("shelf-a")));
        HeldEncodeJobs held = new();
        EncodeJob onTheShelf = Waiting();
        EncodeJob behind = EncodeJob.Queue(EncodeJobId.New(), RecordingId.New(), EncodeProfileId.New(), EncodeDestinationId.New(), EncodeHarness.Primary, EncodeHarness.Queued.AddMinutes(1));
        held.Jobs.AddRange([onTheShelf, behind]);
        held.SourceRoots[onTheShelf.RecordingId] = shelf;
        held.SourceRoots[behind.RecordingId] = EncodeHarness.Primary;
        using DiskThatDoesNotAnswer silent = await DiskThatDoesNotAnswer.OfAsync(shelf);

        EncodeLook look = await Dispatch(held, new EncodeSettings { MostAttempts = 3 }, mounts: mounts, reads: silent.Reads).LookAsync(Cancel);

        Assert.Equal((EncodeClaimStanding.Claimed, behind.Id), (look.Standing, look.Job));
        Assert.Equal((EncodeJobStatus.Queued, EncodeJob.FirstAttempt), (onTheShelf.Status, onTheShelf.Attempt));
    }

    [Fact(DisplayName = "a queue whose every job waits for a disk starts nothing, tells the screens nothing, and says so once until the wait is over")]
    public async Task AQueueWhoseEveryJobWaitsForADiskSaysSoOnce()
    {
        using var disks = new TempTree();
        OutputRoot shelf = new("shelf-a-0a1b2c3d");
        HeldOutputRootMounts mounts = new();
        mounts.Hold(new StorageRootPath(shelf, disks.Under("shelf-a", "carina")));
        HeldEncodeJobs held = new();
        EncodeJob onTheShelf = Waiting();
        held.Jobs.Add(onTheShelf);
        held.SourceRoots[onTheShelf.RecordingId] = shelf;
        SilentEvents events = new();
        HeardOf<EncodeDispatch> heard = new();
        EncodeDispatch dispatch = Dispatch(held, new EncodeSettings { MostAttempts = 3 }, events: events, heard: heard, mounts: mounts);

        EncodeLook first = await dispatch.LookAsync(Cancel);
        EncodeLook second = await dispatch.LookAsync(Cancel);

        Assert.Equal(EncodeClaimStanding.SourcesOutOfReach, first.Standing);
        Assert.Equal(EncodeClaimStanding.SourcesOutOfReach, second.Standing);
        Assert.Null(first.Job);
        Assert.Equal((EncodeJobStatus.Queued, EncodeJob.FirstAttempt), (onTheShelf.Status, onTheShelf.Attempt));
        Assert.Empty(events.Signalled);
        HeardLine told = Assert.Single(heard.Saying("is not within reach"));
        Assert.Equal(LogLevel.Information, told.Level);
    }

    [Fact(DisplayName = "a process that stopped right after a job went back to waiting for its disk finds the job waiting on the same attempt, and puts nothing back")]
    public async Task AProcessThatStoppedAfterAJobWentBackToWaitingFindsItOnTheSameAttempt()
    {
        HeldEncodeJobs held = new();
        EncodeJob job = Waiting();
        job.Start(EncodeHarness.Started);
        job.WaitForItsSource();
        held.Jobs.Add(job);

        EncodeRestartReport report = await Dispatch(held, new EncodeSettings { MostAttempts = 3 }).RecoverAsync(Cancel);

        Assert.Equal(0, report.Found);
        Assert.Equal((EncodeJobStatus.Queued, EncodeJob.FirstAttempt, EncodeHarness.Queued), (job.Status, job.Attempt, job.QueuedAt));
        Assert.Empty(held.Moves);
    }

    [Fact(DisplayName = "BR-ED2-011: a job the ledger holds as running while this process runs none is put back at a look with its attempt counted and a warning saying why, and the job behind it is claimed")]
    public async Task AJobHeldAsRunningWhileThisProcessRunsNoneIsPutBackAtALook()
    {
        HeldEncodeJobs held = new();
        EncodeJob left = Running(attempt: 1);
        EncodeJob behind = Waiting();
        held.Jobs.AddRange([left, behind]);
        HeardOf<EncodeRestart> restart = new();

        EncodeLook look = await Dispatch(held, new EncodeSettings { MostAttempts = 3 }, restartHeard: restart).LookAsync(Cancel);

        Assert.Equal(EncodeClaimStanding.Claimed, look.Standing);
        Assert.Equal(behind.Id, look.Job);
        Assert.Equal((EncodeJobStatus.Queued, 2, Now), (left.Status, left.Attempt, left.QueuedAt));
        HeardLine line = Assert.Single(restart.Saying("stood as running in the ledger"));
        Assert.Equal(LogLevel.Warning, line.Level);
        Assert.Equal(left.Id.Wire, line.Value("Job"));
        Assert.Equal(1, line.Value("Attempt"));
        Assert.Equal(2, line.Value("Next"));
        Assert.Contains("while this process ran no job", line.Text, StringComparison.Ordinal);
        Assert.Equal($"saved {left.Id.Wire} Queued", held.Moves[0]);
    }

    [Fact(DisplayName = "BR-ED2-011: a job the ledger holds as running on its last attempt while this process runs none is given up at a look with a warning, as interrupted")]
    public async Task AJobHeldAsRunningOnItsLastAttemptIsGivenUpAtALook()
    {
        HeldEncodeJobs held = new();
        EncodeJob left = Running(attempt: 3);
        held.Jobs.Add(left);
        HeardOf<EncodeRestart> restart = new();
        SilentEvents events = new();

        EncodeLook look = await Dispatch(held, new EncodeSettings { MostAttempts = 3 }, events: events, restartHeard: restart).LookAsync(Cancel);

        Assert.Equal(EncodeClaimStanding.NothingWaiting, look.Standing);
        Assert.Equal(EncodeJobStatus.Failed, left.Status);
        Assert.Equal(EncodeFailure.Interrupted, left.Failure!.Failure);
        Assert.Contains("while the process ran no job", left.Failure.Note, StringComparison.Ordinal);
        HeardLine line = Assert.Single(restart.Saying("stood as running in the ledger"));
        Assert.Equal(LogLevel.Warning, line.Level);
        Assert.Equal(left.Id.Wire, line.Value("Job"));
        Assert.Equal(3, line.Value("Attempt"));
        Assert.Equal(3, line.Value("Attempts"));
        Assert.Contains("given up", line.Text, StringComparison.Ordinal);
        Assert.Equal([AppEventName.EncodeJobs], events.Signalled);
    }

    [Fact(DisplayName = "BR-ED2-011: a job whose run threw and whose putting back the ledger did not take is put back at the next look, not at the next start, and the queue goes on behind it")]
    public async Task AJobWhosePuttingBackTheLedgerDidNotTakeIsPutBackAtTheNextLook()
    {
        HeldEncodeJobs held = new() { KeepsItsOwnRows = true };
        EncodeJob stuck = Waiting();
        EncodeJob behind = Waiting();
        held.Jobs.AddRange([stuck, behind]);
        bool ledgerIsAway = true;
        held.WhenSaving = _ =>
        {
            if (ledgerIsAway)
            {
                ledgerIsAway = false;

                throw new TimeoutException("the ledger did not answer");
            }
        };
        HeardOf<EncodeRestart> restart = new();
        EncodeDispatch dispatch = Dispatch(held, new EncodeSettings { MostAttempts = 3 }, restartHeard: restart);

        await Assert.ThrowsAsync<TimeoutException>(() => dispatch.LookAsync(Cancel));
        EncodeJobStatus leftAs = held.Jobs.Single(job => job.Id.Equals(stuck.Id)).Status;
        EncodeLook next = await dispatch.LookAsync(Cancel);

        Assert.Equal(EncodeJobStatus.Running, leftAs);
        Assert.Equal(EncodeClaimStanding.Claimed, next.Standing);
        Assert.Equal(behind.Id, next.Job);
        EncodeJob putBack = held.Jobs.Single(job => job.Id.Equals(stuck.Id));
        Assert.Equal((EncodeJobStatus.Queued, 2), (putBack.Status, putBack.Attempt));
        HeardLine line = Assert.Single(restart.Saying("stood as running in the ledger"));
        Assert.Equal(stuck.Id.Wire, line.Value("Job"));
        Assert.Equal(1, line.Value("Attempt"));
    }

    [Fact(DisplayName = "a job whose run throws is put back in the queue with its attempt counted, so it never sits as running with nobody running it")]
    public async Task AJobWhoseRunThrowsIsPutBackInTheQueue()
    {
        var held = new HeldEncodeJobs();
        EncodeJob waiting = Waiting();
        held.Jobs.Add(waiting);

        EncodeLook look = await Dispatch(held, new EncodeSettings { MostAttempts = 3 }).LookAsync(Cancel);

        Assert.Equal(EncodeClaimStanding.Claimed, look.Standing);
        Assert.Equal(waiting.Id, look.Job);
        Assert.Null(look.Ended);
        Assert.Equal(EncodeJobStatus.Queued, waiting.Status);
        Assert.Equal(2, waiting.Attempt);
    }

    [Fact(DisplayName = "a job whose run throws on its last attempt is given up as interrupted")]
    public async Task AJobWhoseRunThrowsOnItsLastAttemptIsGivenUp()
    {
        var held = new HeldEncodeJobs();
        EncodeJob waiting = Waiting();
        held.Jobs.Add(waiting);

        EncodeLook look = await Dispatch(held, new EncodeSettings { MostAttempts = 1 }).LookAsync(Cancel);

        Assert.Equal(EncodeJobStatus.Failed, look.Ended);
        Assert.Equal(EncodeFailure.Interrupted, waiting.Failure!.Failure);
    }

    [Fact(DisplayName = "a job whose run throws with attempts left says so once as a warning that carries what was thrown, the job, the attempt that was discarded and the one it waits for")]
    public async Task AJobWhoseRunThrowsWithAttemptsLeftSaysItWaitsForTheNext()
    {
        var held = new HeldEncodeJobs();
        EncodeJob waiting = Waiting();
        held.Jobs.Add(waiting);
        var heard = new HeardOf<EncodeDispatch>();

        await Dispatch(held, new EncodeSettings { MostAttempts = 3 }, heard: heard).LookAsync(Cancel);

        HeardLine threw = Assert.Single(heard.Saying(" threw on attempt "));
        Assert.Equal(LogLevel.Warning, threw.Level);
        Assert.IsType<InvalidOperationException>(threw.Thrown);
        Assert.Equal(waiting.Id.Wire, threw.Value("Job"));
        Assert.Equal(1, threw.Value("Attempt"));
        Assert.Equal(2, threw.Value("Next"));
        Assert.Contains("waits for attempt 2", threw.Text, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a job whose run throws on its last attempt says so once as an error that carries what was thrown and that the job is given up, and the ledger says the run threw")]
    public async Task AJobWhoseRunThrowsOnItsLastAttemptSaysItIsGivenUp()
    {
        var held = new HeldEncodeJobs();
        EncodeJob waiting = Waiting();
        held.Jobs.Add(waiting);
        var heard = new HeardOf<EncodeDispatch>();

        await Dispatch(held, new EncodeSettings { MostAttempts = 1 }, heard: heard).LookAsync(Cancel);

        HeardLine threw = Assert.Single(heard.Saying(" threw on attempt "));
        Assert.Equal(LogLevel.Error, threw.Level);
        Assert.IsType<InvalidOperationException>(threw.Thrown);
        Assert.Equal(waiting.Id.Wire, threw.Value("Job"));
        Assert.Equal(1, threw.Value("Attempt"));
        Assert.Equal(1, threw.Value("Attempts"));
        Assert.Contains("the job is given up", threw.Text, StringComparison.Ordinal);
        Assert.Contains("the run threw InvalidOperationException", waiting.Failure!.Note, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "a job whose run throws and whose putting back the ledger does not take is not said to wait for its next attempt or to be given up: the error says the ledger still holds it as running and what comes of that")]
    [InlineData(3)]
    [InlineData(1)]
    public async Task AJobWhoseRunThrowsAndWhoseLedgerCouldNotBeToldSaysItIsStillHeldAsRunning(int mostAttempts)
    {
        HeldEncodeJobs held = new();
        EncodeJob waiting = Waiting();
        held.Jobs.Add(waiting);
        held.WhenSaving = _ => throw new TimeoutException("the ledger did not answer");
        HeardOf<EncodeDispatch> heard = new();

        await Assert.ThrowsAsync<TimeoutException>(
            () => Dispatch(held, new EncodeSettings { MostAttempts = mostAttempts }, heard: heard).LookAsync(Cancel));

        HeardLine threw = Assert.Single(heard.Saying(" threw on attempt "));
        Assert.Equal(LogLevel.Error, threw.Level);
        Assert.IsType<InvalidOperationException>(threw.Thrown);
        Assert.Equal(waiting.Id.Wire, threw.Value("Job"));
        Assert.Equal(1, threw.Value("Attempt"));
        Assert.Contains("the ledger could not be told", threw.Text, StringComparison.Ordinal);
        Assert.Contains("still holds the job as running", threw.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("waits for attempt", threw.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("is given up", threw.Text, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a job that ended and then threw says so once as an error after its ending is written, naming the job, the attempt and how it ended")]
    public async Task AJobThatEndedAndThenThrewSaysItsEndingIsWrittenOnceItIs()
    {
        HeldEncodeJobs held = new();
        EncodeJob waiting = Waiting();
        held.Jobs.Add(waiting);
        HeardOf<EncodeDispatch> heard = new();
        int writtenWhenSaid = -1;
        heard.WhenSaying = line =>
        {
            if (line.Text.Contains(" after it had ended ", StringComparison.Ordinal))
            {
                writtenWhenSaid = held.Moves.IndexOf($"wrote the ending {waiting.Id.Wire} Failed");
            }
        };

        await Dispatch(
                held,
                new EncodeSettings { MostAttempts = 3 },
                whenRun: claimed => claimed.Fail(EncodeFailure.FfmpegExitedNonZero, "the programme exited 1", Now),
                heard: heard)
            .LookAsync(Cancel);

        HeardLine threw = Assert.Single(heard.Saying(" after it had ended "));
        Assert.Equal(LogLevel.Error, threw.Level);
        Assert.IsType<InvalidOperationException>(threw.Thrown);
        Assert.Equal(waiting.Id.Wire, threw.Value("Job"));
        Assert.Equal(1, threw.Value("Attempt"));
        Assert.Equal(EncodeJobStatus.Failed, threw.Value("Status"));
        Assert.Contains("the ledger has that ending written to it", threw.Text, StringComparison.Ordinal);
        Assert.True(writtenWhenSaid >= 0, "the line said the ending was written before the ledger had taken it");
    }

    [Fact(DisplayName = "a job that ended and then threw, whose ending the ledger does not take, says the ending is not written yet and is offered again, not that it is written")]
    public async Task AJobThatEndedAndThenThrewSaysItsEndingIsNotWrittenWhenTheLedgerDoesNotTakeIt()
    {
        HeldEncodeJobs held = new();
        EncodeJob waiting = Waiting();
        held.Jobs.Add(waiting);
        held.WhenWritingTheEnding = _ => throw new TimeoutException("the ledger did not answer");
        HeardOf<EncodeDispatch> heard = new();

        await Assert.ThrowsAsync<TimeoutException>(
            () => Dispatch(
                    held,
                    new EncodeSettings { MostAttempts = 3 },
                    whenRun: claimed => claimed.Fail(EncodeFailure.FfmpegExitedNonZero, "the programme exited 1", Now),
                    heard: heard)
                .LookAsync(Cancel));

        HeardLine threw = Assert.Single(heard.Saying(" after it had ended "));
        Assert.Equal(LogLevel.Error, threw.Level);
        Assert.IsType<InvalidOperationException>(threw.Thrown);
        Assert.Contains("the ledger has not taken that ending yet, and it is offered again at the next look", threw.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("written to", threw.Text, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a job that ended and then threw, which another hand moved in the ledger meanwhile, says the ledger's word stands")]
    public async Task AJobThatEndedAndThenThrewSaysTheLedgersWordStandsWhenAnotherHandMovedIt()
    {
        HeldEncodeJobs held = new();
        EncodeJob waiting = Waiting();
        held.Jobs.Add(waiting);
        held.WhenWritingTheEnding = _ => false;
        HeardOf<EncodeDispatch> heard = new();

        await Dispatch(
                held,
                new EncodeSettings { MostAttempts = 3 },
                whenRun: claimed => claimed.Fail(EncodeFailure.FfmpegExitedNonZero, "the programme exited 1", Now),
                heard: heard)
            .LookAsync(Cancel);

        HeardLine threw = Assert.Single(heard.Saying(" after it had ended "));
        Assert.Contains("the ledger holds the job as another hand left it, and that stands", threw.Text, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "while someone is watching, the queue says it waits once when the waiting begins and once when it is over, however many looks fall in between")]
    public async Task TheQueueSaysItWaitsOnceWhenItBeginsAndOnceWhenItIsOver()
    {
        var held = new HeldEncodeJobs();
        var watching = new Watching(1);
        var heard = new HeardOf<EncodeDispatch>();
        EncodeDispatch dispatch = Dispatch(held, OnTheCard, viewers: watching.Budget, heard: heard);

        await dispatch.LookAsync(Cancel);
        await dispatch.LookAsync(Cancel);
        await dispatch.LookAsync(Cancel);
        watching.AllLeave();
        await dispatch.LookAsync(Cancel);
        await dispatch.LookAsync(Cancel);

        HeardLine[] kept = [.. heard.Lines.Where(line => line.Level >= LogLevel.Information)];
        Assert.Equal(2, kept.Length);
        Assert.Contains("someone watching, so the queue waits", kept[0].Text, StringComparison.Ordinal);
        Assert.Contains("no longer waits", kept[1].Text, StringComparison.Ordinal);
        Assert.Equal(EncodeClaimStanding.AViewerHoldsTheCard, kept[1].Value("Waited"));
        Assert.All(kept, line => Assert.Equal(LogLevel.Information, line.Level));
    }

    [Fact(DisplayName = "a queue that never waited says nothing about waiting, and one held back by a job another process claimed meanwhile says so once")]
    public async Task AQueueThatNeverWaitedSaysNothingAndOneHeldBackByARunningJobSaysSoOnce()
    {
        var empty = new HeardOf<EncodeDispatch>();
        EncodeDispatch idle = Dispatch(new HeldEncodeJobs(), new EncodeSettings(), heard: empty);
        HeldEncodeJobs held = new() { AnotherIsRunningElsewhere = true };
        held.Jobs.Add(Waiting());
        var heard = new HeardOf<EncodeDispatch>();
        EncodeDispatch behind = Dispatch(held, new EncodeSettings(), heard: heard);

        await idle.LookAsync(Cancel);
        await idle.LookAsync(Cancel);
        await behind.LookAsync(Cancel);
        await behind.LookAsync(Cancel);

        Assert.DoesNotContain(empty.Lines, line => line.Level >= LogLevel.Information);
        HeardLine waits = Assert.Single(heard.Lines, line => line.Level >= LogLevel.Information);
        Assert.Contains("a running job this process is not running", waits.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AJobGivenUpAfterItsRunThrewHasWhatItStillOwesARemovalForSwept()
    {
        using TempTree shelf = new();
        HeldEncodeJobs held = new();
        EncodeJob waiting = Waiting();
        held.Jobs.Add(waiting);
        HeldEncodeScratch scratch = new();
        EncodeFileName work = EncodeFileName.Working(waiting.RecordingId, waiting.Id, 1);
        File.WriteAllText(shelf.Under(work.Value), "half a picture");
        EncodeScratchFile owed = EncodeScratchFile.Record(
            EncodeScratchFileId.New(),
            waiting.Id,
            EncodeScratchKind.WorkFile,
            EncodeHarness.Primary,
            work,
            Now);
        scratch.Files.Add(owed);

        EncodeLook look = await Dispatch(
                held,
                new EncodeSettings { MostAttempts = 1, OutputRoots = [new StorageRootPath(EncodeHarness.Primary, shelf.Root)] },
                scratch)
            .LookAsync(Cancel);

        Assert.Equal(EncodeJobStatus.Failed, look.Ended);
        Assert.False(File.Exists(shelf.Under(work.Value)), "the work file of a job given up was left on the disk");
        Assert.Equal(EncodeScratchFate.Removed, owed.Fate);
    }

    [Fact]
    public async Task AJobPutBackAfterItsRunThrewKeepsItsWorkFileOwedUntilItEnds()
    {
        using TempTree shelf = new();
        HeldEncodeJobs held = new();
        EncodeJob waiting = Waiting();
        held.Jobs.Add(waiting);
        HeldEncodeScratch scratch = new();
        EncodeFileName work = EncodeFileName.Working(waiting.RecordingId, waiting.Id, 1);
        File.WriteAllText(shelf.Under(work.Value), "half a picture");
        EncodeScratchFile owed = EncodeScratchFile.Record(
            EncodeScratchFileId.New(),
            waiting.Id,
            EncodeScratchKind.WorkFile,
            EncodeHarness.Primary,
            work,
            Now);
        scratch.Files.Add(owed);

        EncodeLook look = await Dispatch(
                held,
                new EncodeSettings { MostAttempts = 3, OutputRoots = [new StorageRootPath(EncodeHarness.Primary, shelf.Root)] },
                scratch)
            .LookAsync(Cancel);

        Assert.Null(look.Ended);
        Assert.True(File.Exists(shelf.Under(work.Value)));
        Assert.True(owed.IsOwedARemoval);
    }

    [Fact(DisplayName = "a job called off while it ran is left as the ledger says, and what it still owes a removal for is swept")]
    public async Task AJobCalledOffWhileItRanIsLeftAsTheLedgerSays()
    {
        var held = new HeldEncodeJobs();
        EncodeJob waiting = Waiting();
        held.Jobs.Add(waiting);
        var scratch = new HeldEncodeScratch();
        EncodeScratchFile owed = EncodeScratchFile.Record(
            EncodeScratchFileId.New(),
            waiting.Id,
            EncodeScratchKind.WorkFile,
            EncodeHarness.Primary,
            EncodeFileName.Working(waiting.RecordingId, waiting.Id, 1),
            Now);
        scratch.Files.Add(owed);

        EncodeLook look = await Dispatch(
                held,
                new EncodeSettings { MostAttempts = 3, OutputRoots = [new StorageRootPath(EncodeHarness.Primary, Path.GetTempPath())] },
                scratch,
                whenRun: claimed =>
                {
                    claimed.Cancel(Now);

                    throw new EncodeJobMovedMeanwhileException(claimed.Id);
                })
            .LookAsync(Cancel);

        Assert.Equal(EncodeClaimStanding.Claimed, look.Standing);
        Assert.Equal(waiting.Id, look.Job);
        Assert.Equal(EncodeJobStatus.Cancelled, look.Ended);
        Assert.Equal(EncodeJobStatus.Cancelled, waiting.Status);
        Assert.Equal(1, waiting.Attempt);
        Assert.Equal(EncodeScratchFate.AlreadyGone, owed.Fate);
        Assert.DoesNotContain(held.Moves, move => move.StartsWith("saved", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AJobThatEndedAndThenThrewHasItsEndingWrittenRatherThanLeftRunningInTheLedger()
    {
        var held = new HeldEncodeJobs();
        EncodeJob waiting = Waiting();
        held.Jobs.Add(waiting);
        var scratch = new HeldEncodeScratch();
        EncodeScratchFile owed = EncodeScratchFile.Record(
            EncodeScratchFileId.New(),
            waiting.Id,
            EncodeScratchKind.WorkFile,
            EncodeHarness.Primary,
            EncodeFileName.Working(waiting.RecordingId, waiting.Id, 1),
            Now);
        scratch.Files.Add(owed);

        EncodeLook look = await Dispatch(
                held,
                new EncodeSettings { MostAttempts = 3, OutputRoots = [new StorageRootPath(EncodeHarness.Primary, Path.GetTempPath())] },
                scratch,
                whenRun: claimed => claimed.Fail(EncodeFailure.FfmpegExitedNonZero, "the programme exited 1", Now))
            .LookAsync(Cancel);

        Assert.Equal(EncodeJobStatus.Failed, look.Ended);
        Assert.Equal(1, waiting.Attempt);
        Assert.Contains($"wrote the ending {waiting.Id.Wire} Failed", held.Moves);
        Assert.False(owed.IsOwedARemoval, "the work file of a job whose ending was written is still owed a removal");
    }

    [Fact]
    public async Task AnEndingTheLedgerCouldNotTakeIsWrittenAtTheNextLookBeforeAnotherJobIsClaimed()
    {
        var held = new HeldEncodeJobs();
        EncodeJob first = Waiting();
        held.Jobs.Add(first);
        bool ledgerIsAway = true;
        held.WhenWritingTheEnding = _ => ledgerIsAway ? throw new TimeoutException("the ledger did not answer") : true;
        EncodeDispatch dispatch = Dispatch(
            held,
            new EncodeSettings { MostAttempts = 3 },
            whenRun: claimed =>
            {
                if (claimed.Id.Equals(first.Id))
                {
                    claimed.Name(EncodeFileName.Artefact(claimed.RecordingId, claimed.ProfileId));
                    claimed.Complete(Now);
                }
            });

        await Assert.ThrowsAsync<TimeoutException>(() => dispatch.LookAsync(Cancel));
        ledgerIsAway = false;
        held.Jobs.Add(Waiting());
        await dispatch.LookAsync(Cancel);

        int written = held.Moves.IndexOf($"wrote the ending {first.Id.Wire} Completed");
        int claimedNext = held.Moves.FindLastIndex(move => move.StartsWith("claimed", StringComparison.Ordinal));
        Assert.True(written >= 0, "the ending of the job that completed was never written");
        Assert.True(written < claimedNext, "another job was claimed before the ending of the last one was written");
    }

    [Fact]
    public async Task AnEndingTheLedgerNeverTakesIsGivenUpAfterAFewLooksAndTheNextJobIsClaimed()
    {
        var held = new HeldEncodeJobs();
        EncodeJob first = Waiting();
        held.Jobs.Add(first);
        held.WhenWritingTheEnding = _ => throw new InvalidOperationException("the row breaks a constraint");
        EncodeDispatch dispatch = Dispatch(
            held,
            new EncodeSettings { MostAttempts = 3 },
            whenRun: claimed =>
            {
                if (claimed.Id.Equals(first.Id))
                {
                    claimed.Fail(EncodeFailure.FfmpegExitedNonZero, "the programme exited 1", Now);
                }
            });

        await Assert.ThrowsAsync<InvalidOperationException>(() => dispatch.LookAsync(Cancel));
        EncodeJob next = Waiting();
        held.Jobs.Add(next);
        EncodeLook? claimedNext = null;

        for (int look = 1; look < EncodeDispatch.MostTriesAtAnEnding && claimedNext is null; look++)
        {
            try
            {
                EncodeLook answered = await dispatch.LookAsync(Cancel);
                claimedNext = answered.Standing is EncodeClaimStanding.Claimed ? answered : null;
            }
            catch (InvalidOperationException)
            {
            }
        }

        Assert.NotNull(claimedNext);
        Assert.Equal(next.Id, claimedNext.Job);
    }

    [Fact(DisplayName = "an ending the ledger refuses three times closes the row as failed, so the row is not left running and the next job is claimed")]
    public async Task AnEndingTheLedgerRefusesThreeTimesClosesTheRowAsFailed()
    {
        HeldEncodeJobs held = new() { KeepsItsOwnRows = true };
        EncodeJob first = Waiting();
        held.Jobs.Add(first);
        held.WhenWritingTheEnding = _ => throw new InvalidOperationException("the row breaks a constraint");
        HeldEncodeScratch scratch = new();
        EncodeScratchFile owed = EncodeScratchFile.Record(
            EncodeScratchFileId.New(),
            first.Id,
            EncodeScratchKind.WorkFile,
            EncodeHarness.Primary,
            EncodeFileName.Working(first.RecordingId, first.Id, 1),
            Now);
        scratch.Files.Add(owed);
        EncodeDispatch dispatch = Dispatch(
            held,
            new EncodeSettings { MostAttempts = 3, OutputRoots = [new StorageRootPath(EncodeHarness.Primary, Path.GetTempPath())] },
            scratch,
            whenRun: claimed =>
            {
                if (claimed.Id.Equals(first.Id))
                {
                    claimed.Name(EncodeFileName.Artefact(claimed.RecordingId, claimed.ProfileId));
                    claimed.Complete(Now);
                }
            });

        for (int look = 1; look < EncodeDispatch.MostTriesAtAnEnding; look++)
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => dispatch.LookAsync(Cancel));
        }

        EncodeJob next = Waiting();
        held.Jobs.Add(next);
        EncodeLook after = await dispatch.LookAsync(Cancel);

        EncodeJob closed = held.Jobs.Single(job => job.Id.Equals(first.Id));
        Assert.Equal(EncodeJobStatus.Failed, closed.Status);
        Assert.Equal(EncodeFailure.EndingNotKept, closed.Failure!.Failure);
        Assert.Contains("Completed", closed.Failure.Note, StringComparison.Ordinal);
        Assert.Equal(Now, closed.EndedAt);
        Assert.Equal(1, closed.Attempt);
        Assert.Equal(EncodeClaimStanding.Claimed, after.Standing);
        Assert.Equal(next.Id, after.Job);
        Assert.False(owed.IsOwedARemoval, "the work file of a job closed as failed is still owed a removal");
    }

    [Fact(DisplayName = "an artefact placed by a job whose ending the ledger refused is removed, and the row lets go of its name, so the same profile can be made again")]
    public async Task AnArtefactPlacedByAJobWhoseEndingWasRefusedIsRemoved()
    {
        using TempTree room = new();
        HeldEncodeJobs held = new() { KeepsItsOwnRows = true };
        EncodeJob first = Waiting();
        held.Jobs.Add(first);
        held.WhenWritingTheEnding = _ => throw new InvalidOperationException("the row breaks a constraint");
        string artefact = Path.Combine(room.Root, EncodeFileName.Artefact(first.RecordingId, first.ProfileId).Value);
        EncodeDispatch dispatch = Dispatch(
            held,
            new EncodeSettings { MostAttempts = 3, OutputRoots = [new StorageRootPath(EncodeHarness.Primary, room.Root)] },
            whenRun: claimed => Place(held, claimed, artefact));

        await LookUntilTheEndingIsGivenUpAsync(dispatch);

        EncodeJob closed = held.Jobs.Single(job => job.Id.Equals(first.Id));
        Assert.Equal(EncodeFailure.EndingNotKept, closed.Failure!.Failure);
        Assert.False(File.Exists(artefact), "the file nothing names as an artefact is still in the way of making it again");
        Assert.Equal(Now, closed.NameGivenUpAt);
    }

    [Fact(DisplayName = "an artefact placed by a job making it again whose ending the ledger refused stays, while the earlier job still names that file")]
    public async Task AnArtefactAnEarlierJobStillNamesStaysWhenTheEndingOfTheJobMakingItAgainIsRefused()
    {
        using TempTree room = new();
        HeldEncodeJobs held = new() { KeepsItsOwnRows = true };
        var recording = RecordingId.New();
        var profile = EncodeProfileId.New();
        var destination = EncodeDestinationId.New();
        EncodeFileName name = EncodeFileName.Artefact(recording, profile);
        EncodeJob made = EncodeJob.Queue(EncodeJobId.New(), recording, profile, destination, EncodeHarness.Primary, EncodeHarness.Queued);
        made.Start(EncodeHarness.Started);
        made.Name(name);
        made.Complete(EncodeHarness.Started);
        made.GiveUpTheName(Now);
        EncodeJob again = EncodeJob.QueueAgain(EncodeJobId.New(), recording, profile, destination, EncodeHarness.Primary, EncodeHarness.Queued);
        held.Jobs.Add(made);
        held.Jobs.Add(again);
        held.WhenWritingTheEnding = _ => throw new InvalidOperationException("the row breaks a constraint");
        string artefact = Path.Combine(room.Root, name.Value);
        EncodeDispatch dispatch = Dispatch(
            held,
            new EncodeSettings { MostAttempts = 3, OutputRoots = [new StorageRootPath(EncodeHarness.Primary, room.Root)] },
            whenRun: claimed => Place(held, claimed, artefact));

        await LookUntilTheEndingIsGivenUpAsync(dispatch);

        Assert.Equal(EncodeFailure.EndingNotKept, held.Jobs.Single(job => job.Id.Equals(again.Id)).Failure!.Failure);
        Assert.Equal("the picture", File.ReadAllText(artefact));
    }

    private static void Place(HeldEncodeJobs held, EncodeJob claimed, string artefact)
    {
        EncodeFileName name = EncodeFileName.Artefact(claimed.RecordingId, claimed.ProfileId);
        held.Jobs.Single(job => job.Id.Equals(claimed.Id)).Name(name);
        claimed.Name(name);
        File.WriteAllText(artefact, "the picture");
        claimed.Complete(Now);
    }

    [Fact(DisplayName = "an ending that was itself a failure is closed saying which failure it was")]
    public async Task AnEndingThatWasItselfAFailureIsClosedSayingWhichFailureItWas()
    {
        HeldEncodeJobs held = new() { KeepsItsOwnRows = true };
        EncodeJob first = Waiting();
        held.Jobs.Add(first);
        held.WhenWritingTheEnding = _ => throw new InvalidOperationException("the row breaks a constraint");
        EncodeDispatch dispatch = Dispatch(
            held,
            new EncodeSettings { MostAttempts = 3 },
            whenRun: claimed => claimed.Fail(EncodeFailure.NotEnoughRoom, "the disk is full", Now));

        await LookUntilTheEndingIsGivenUpAsync(dispatch);

        EncodeJob closed = held.Jobs.Single(job => job.Id.Equals(first.Id));
        Assert.Equal(EncodeFailure.EndingNotKept, closed.Failure!.Failure);
        Assert.Contains("Failed", closed.Failure.Note, StringComparison.Ordinal);
        Assert.Contains(nameof(EncodeFailure.NotEnoughRoom), closed.Failure.Note, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a row that cannot be closed either is closed at the next look, before another job is claimed")]
    public async Task ARowThatCannotBeClosedEitherIsClosedAtTheNextLook()
    {
        HeldEncodeJobs held = new() { KeepsItsOwnRows = true };
        EncodeJob first = Waiting();
        held.Jobs.Add(first);
        held.WhenWritingTheEnding = _ => throw new InvalidOperationException("the row breaks a constraint");
        bool ledgerIsAway = false;
        held.WhenSaving = _ =>
        {
            if (ledgerIsAway)
            {
                throw new TimeoutException("the ledger did not answer");
            }
        };
        EncodeDispatch dispatch = Dispatch(
            held,
            new EncodeSettings { MostAttempts = 3 },
            whenRun: claimed =>
            {
                if (claimed.Id.Equals(first.Id))
                {
                    claimed.Cancel(Now);
                }
            });

        for (int look = 1; look < EncodeDispatch.MostTriesAtAnEnding; look++)
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => dispatch.LookAsync(Cancel));
        }

        ledgerIsAway = true;
        await Assert.ThrowsAsync<TimeoutException>(() => dispatch.LookAsync(Cancel));
        Assert.Equal(EncodeJobStatus.Running, held.Jobs.Single(job => job.Id.Equals(first.Id)).Status);

        ledgerIsAway = false;
        EncodeJob next = Waiting();
        held.Jobs.Add(next);
        EncodeLook after = await dispatch.LookAsync(Cancel);

        EncodeJob closed = held.Jobs.Single(job => job.Id.Equals(first.Id));
        Assert.Equal(EncodeJobStatus.Failed, closed.Status);
        Assert.Equal(EncodeFailure.EndingNotKept, closed.Failure!.Failure);
        Assert.Contains("Cancelled", closed.Failure.Note, StringComparison.Ordinal);
        Assert.Equal(next.Id, after.Job);
    }

    [Fact(DisplayName = "a row another hand moved while its ending was being refused is left as that hand left it")]
    public async Task ARowAnotherHandMovedWhileItsEndingWasBeingRefusedIsLeftAsThatHandLeftIt()
    {
        HeldEncodeJobs held = new() { KeepsItsOwnRows = true };
        EncodeJob first = Waiting();
        held.Jobs.Add(first);
        held.WhenWritingTheEnding = _ => throw new InvalidOperationException("the row breaks a constraint");
        EncodeDispatch dispatch = Dispatch(
            held,
            new EncodeSettings { MostAttempts = 3 },
            whenRun: claimed => claimed.Fail(EncodeFailure.FfmpegExitedNonZero, "the programme exited 1", Now));

        await Assert.ThrowsAsync<InvalidOperationException>(() => dispatch.LookAsync(Cancel));
        held.Jobs.Single(job => job.Id.Equals(first.Id)).Cancel(Now);
        await LookUntilTheEndingIsGivenUpAsync(dispatch, alreadyLooked: 1);

        EncodeJob left = held.Jobs.Single(job => job.Id.Equals(first.Id));
        Assert.Equal(EncodeJobStatus.Cancelled, left.Status);
        Assert.Null(left.Failure);
        Assert.DoesNotContain(held.Moves, move => move.StartsWith("saved", StringComparison.Ordinal));
    }

    private static async Task LookUntilTheEndingIsGivenUpAsync(EncodeDispatch dispatch, int alreadyLooked = 0)
    {
        for (int look = alreadyLooked + 1; look < EncodeDispatch.MostTriesAtAnEnding; look++)
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => dispatch.LookAsync(Cancel));
        }

        await dispatch.LookAsync(Cancel);
    }

    [Fact(DisplayName = "While the card is making a picture for someone watching, a look bound for the card asks the ledger nothing and says why")]
    public async Task WhileSomeoneIsWatchingALookBoundForTheCardAsksTheLedgerNothing()
    {
        var held = new HeldEncodeJobs();
        EncodeJob waiting = Waiting();
        held.Jobs.Add(waiting);

        EncodeLook look = await Dispatch(held, OnTheCard, viewers: new Watching(1).Budget).LookAsync(Cancel);

        Assert.Equal(EncodeClaimStanding.AViewerHoldsTheCard, look.Standing);
        Assert.Null(look.Job);
        Assert.Null(look.Ended);
        Assert.Equal(EncodeJobStatus.Queued, waiting.Status);
        Assert.Equal(EncodeJob.FirstAttempt, waiting.Attempt);
        Assert.Empty(held.Moves);
    }

    [Fact(DisplayName = "A look bound for the card takes the job as soon as nobody is watching any more")]
    public async Task ALookBoundForTheCardTakesTheJobOnceNobodyIsWatching()
    {
        var held = new HeldEncodeJobs();
        held.Jobs.Add(Waiting());
        var viewers = new Watching(1);
        EncodeDispatch dispatch = Dispatch(held, OnTheCard, viewers: viewers.Budget);

        EncodeLook waited = await dispatch.LookAsync(Cancel);
        viewers.AllLeave();
        EncodeLook took = await dispatch.LookAsync(Cancel);

        Assert.Equal(EncodeClaimStanding.AViewerHoldsTheCard, waited.Standing);
        Assert.Equal(EncodeClaimStanding.Claimed, took.Standing);
    }

    [Fact(DisplayName = "A look bound for the processor starts a job while someone is watching, because it takes no card")]
    public async Task ALookBoundForTheProcessorStartsAJobWhileSomeoneIsWatching()
    {
        var held = new HeldEncodeJobs();
        held.Jobs.Add(Waiting());

        EncodeLook look = await Dispatch(held, new EncodeSettings { MostAttempts = 3 }, viewers: new Watching(2).Budget).LookAsync(Cancel);

        Assert.Equal(EncodeClaimStanding.Claimed, look.Standing);
    }

    [Fact(DisplayName = "A look on a machine deployed for the card starts a job while someone is watching once the processor was chosen in the settings")]
    public async Task ALookStartsAJobWhileSomeoneIsWatchingOnceTheProcessorWasChosen()
    {
        var held = new HeldEncodeJobs();
        held.Jobs.Add(Waiting());

        EncodeLook look = await Dispatch(held, OnTheCard, viewers: new Watching(1).Budget, chosen: EncodeEncoderChoice.Software)
            .LookAsync(Cancel);

        Assert.Equal(EncodeClaimStanding.Claimed, look.Standing);
    }

    [Fact(DisplayName = "A look on a machine deployed for the processor gives way to someone watching once the card was chosen in the settings")]
    public async Task ALookGivesWayToSomeoneWatchingOnceTheCardWasChosen()
    {
        var held = new HeldEncodeJobs();
        held.Jobs.Add(Waiting());

        EncodeLook look = await Dispatch(
            held,
            new EncodeSettings { MostAttempts = 3 },
            viewers: new Watching(1).Budget,
            chosen: EncodeEncoderChoice.Vaapi).LookAsync(Cancel);

        Assert.Equal(EncodeClaimStanding.AViewerHoldsTheCard, look.Standing);
    }

    [Fact(DisplayName = "A look bound for a card this machine cannot use starts a job while someone is watching, because it will swerve to the processor")]
    public async Task ALookBoundForACardThisMachineCannotUseStartsAJob()
    {
        var held = new HeldEncodeJobs();
        held.Jobs.Add(Waiting());

        EncodeLook look = await Dispatch(held, OnTheCard, viewers: new Watching(1).Budget, cardIsUsable: false).LookAsync(Cancel);

        Assert.Equal(EncodeClaimStanding.Claimed, look.Standing);
    }

    [Fact]
    public async Task ALookThatGaveWayToSomeoneWatchingTellsTheScreensNothing()
    {
        var held = new HeldEncodeJobs();
        held.Jobs.Add(Waiting());
        var events = new SilentEvents();

        await Dispatch(held, OnTheCard, viewers: new Watching(1).Budget, events: events).LookAsync(Cancel);

        Assert.Empty(events.Signalled);
    }

    private sealed class Watching
    {
        private readonly List<ITranscodeSeat> seats = [];

        public Watching(int viewers)
        {
            for (int seated = 0; seated < viewers; seated++)
            {
                seats.Add(Budget.Claim(TranscodePurpose.Live).Seat!);
            }
        }

        public TranscodeBudget Budget { get; } = new(new TranscodeBudgetSettings { AtOnce = 4 });

        public void AllLeave()
        {
            foreach (ITranscodeSeat seat in seats)
            {
                seat.Dispose();
            }

            seats.Clear();
        }
    }

    private static EncodeJob Waiting()
        => EncodeJob.Queue(EncodeJobId.New(), RecordingId.New(), EncodeProfileId.New(), EncodeDestinationId.New(), EncodeHarness.Primary, EncodeHarness.Queued);

    private static EncodeJob Running(int attempt)
        => EncodeJob.Rehydrate(
            EncodeJobId.New(),
            RecordingId.New(),
            EncodeProfileId.New(),
            EncodeDestinationId.New(),
            EncodeHarness.Primary,
            EncodeJobStatus.Running,
            attempt,
            EncodeHarness.Queued,
            EncodeHarness.Started,
            null,
            null,
            null,
            null,
            null,
            null,
            null,
            null);

    [Fact]
    public async Task ALookThatStartedAJobTellsTheScreensTheJobsMoved()
    {
        var held = new HeldEncodeJobs();
        held.Jobs.Add(Waiting());
        var events = new SilentEvents();

        await Dispatch(held, new EncodeSettings { MostAttempts = 3 }, events: events).LookAsync(Cancel);

        Assert.Equal([AppEventName.EncodeJobs], events.Signalled);
    }

    [Fact]
    public async Task ALookAtAnEmptyQueueTellsTheScreensNothing()
    {
        var held = new HeldEncodeJobs();
        var events = new SilentEvents();
        EncodeDispatch dispatch = Dispatch(held, new EncodeSettings(), events: events);

        await dispatch.LookAsync(Cancel);
        await dispatch.LookAsync(Cancel);
        await dispatch.LookAsync(Cancel);

        Assert.Empty(events.Signalled);
    }

    [Fact]
    public async Task AStartUpThatPutNoJobBackTellsTheScreensNothing()
    {
        var held = new HeldEncodeJobs();
        held.Jobs.Add(Waiting());
        var events = new SilentEvents();

        await Dispatch(held, new EncodeSettings(), events: events).RecoverAsync(Cancel);

        Assert.Empty(events.Signalled);
    }

    [Fact]
    public async Task AStartUpThatPutAJobBackTellsTheScreensTheJobsMoved()
    {
        var held = new HeldEncodeJobs();
        held.Jobs.Add(Running(attempt: 1));
        var events = new SilentEvents();

        await Dispatch(held, new EncodeSettings { MostAttempts = 3 }, events: events).RecoverAsync(Cancel);

        Assert.Equal([AppEventName.EncodeJobs], events.Signalled);
    }

    private static EncodeDispatch Dispatch(
        HeldEncodeJobs held,
        EncodeSettings settings,
        HeldEncodeScratch? scratch = null,
        Action<EncodeJob>? whenRun = null,
        SilentEvents? events = null,
        ITranscodeBudget? viewers = null,
        bool cardIsUsable = true,
        HeardOf<EncodeDispatch>? heard = null,
        HeardOf<EncodeRestart>? restartHeard = null,
        EncodeEncoderChoice chosen = EncodeEncoderChoice.Auto,
        IOutputRootMounts? mounts = null,
        HandTurnedClock? turned = null,
        BoundedDiskReads? reads = null)
    {
        HandTurnedClock clock = turned ?? new HandTurnedClock(new DateTimeOffset(Now));
        var services = new ServiceCollection();
        services.AddScoped<IEncodeJobRepository>(_ => held);
        services.AddScoped<RecordingEncodeDomainService>();
        services.AddScoped(provider => new EncodeRestart(
            held,
            new ScriptedStrays(),
            provider.GetRequiredService<EncodeScratchCleaner>(),
            new EncodeArtefactSuccession(
                held,
                scratch ?? new HeldEncodeScratch(),
                new UnguardedWrites(),
                provider.GetRequiredService<EncodeScratchCleaner>(),
                clock,
                NullLogger<EncodeArtefactSuccession>.Instance),
            settings,
            clock,
            restartHeard is null ? NullLogger<EncodeRestart>.Instance : restartHeard));
        services.AddScoped(_ => new EncodeScratchCleaner(
            scratch ?? new HeldEncodeScratch(),
            new EncodePlaces(new OutputRootMounts(new IntegritySettings()), settings),
            clock,
            NullLogger<EncodeScratchCleaner>.Instance));
        services.AddScoped<EncodeJobRunner>(_ =>
        {
            whenRun?.Invoke(
                held.KeepsItsOwnRows ? held.HandedOut! : held.Jobs.Single(job => job.Status is EncodeJobStatus.Running));

            throw new InvalidOperationException("this run cannot be built");
        });

        var machine = new AskedMachine();

        if (cardIsUsable)
        {
            machine.Can = WithACard;
        }

        services.AddScoped<IEncodeAutoRunReader>(_ => new StandingEncodeAutoRun(
            new EncodeAutoRunStanding(true, 2, true, Now) { Encoder = chosen }));

        IServiceScopeFactory scopes = services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>();

        return new EncodeDispatch(
            scopes,
            settings,
            new EncodeQueueTurn(
                settings,
                viewers ?? new TranscodeBudget(new TranscodeBudgetSettings()),
                machine,
                new MachineSettings(),
                scopes),
            new RecordingSources(
                mounts ?? new OutputRootMounts(new IntegritySettings()),
                reads ?? new BoundedDiskReads(TimeProvider.System),
                clock),
            events ?? new SilentEvents(),
            clock,
            heard is null ? NullLogger<EncodeDispatch>.Instance : heard);
    }
}
