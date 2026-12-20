using Carina.Domain.Base;
using Carina.Domain.Channels;
using Carina.Domain.Encodings;
using Carina.Domain.Programmes;
using Carina.Domain.Recordings;
using Carina.Domain.Reservations;
using Carina.Infrastructure.Persistence;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Carina.Infrastructure.Tests.DbIntegration.Domain.Encodings;

[Collection(RepositoryDatabaseCollection.Name)]
[Trait("Category", "DbIntegration")]
public sealed class EncodePaceReaderTests(RepositoryDatabase database) : IAsyncLifetime
{
    private static readonly DateTime Now = new(2026, 12, 20, 12, 0, 0, DateTimeKind.Utc);

    private static readonly DateTime Since = Now.AddDays(-7);

    private static readonly OutputRoot Primary = new("primary");

    private static readonly CancellationToken Cancel = CancellationToken.None;

    private static int recordingsBegun;

    private readonly ServiceProvider container = database.Infrastructure();

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync() => await container.DisposeAsync();

    [Fact(DisplayName = "the jobs waiting are answered with the length their recording wrote, and finished, failed and cancelled jobs are not among them")]
    public async Task TheJobsWaitingAreAnsweredWithTheLengthTheirRecordingWrote()
    {
        (EncodeProfile profile, EncodeDestination destination) = await DefinedAsync();
        EncodeJob waiting = await JobAsync(profile, destination, EncodeJobStatus.Queued, TimeSpan.FromMinutes(30), null, null);
        EncodeJob failed = await JobAsync(profile, destination, EncodeJobStatus.Failed, TimeSpan.FromMinutes(32), Now.AddHours(-2), Now.AddHours(-1));
        EncodeJob cancelled = await JobAsync(profile, destination, EncodeJobStatus.Cancelled, TimeSpan.FromMinutes(33), null, Now.AddHours(-1));
        EncodeJob finished = await JobAsync(profile, destination, EncodeJobStatus.Completed, TimeSpan.FromMinutes(34), Now.AddHours(-2), Now.AddHours(-1));
        EncodeJobId[] ours = [waiting.Id, failed.Id, cancelled.Id, finished.Id];

        EncodePace pace = await ReadAsync(profile.Id);

        Assert.Equal(
            [new EncodeWaitingLength(waiting.Id, TimeSpan.FromMinutes(30))],
            pace.Waiting.Where(each => ours.Contains(each.Job)));
    }

    [Theory]
    [InlineData(0.25)]
    [InlineData(null)]
    public async Task TheJobRunningIsAnsweredWithHowFarItGot(double? done)
    {
        await NothingElseRunsAsync();
        (EncodeProfile profile, EncodeDestination destination) = await DefinedAsync();
        EncodeJob running = await JobAsync(profile, destination, EncodeJobStatus.Running, TimeSpan.FromMinutes(31), Now.AddHours(-1), null, done);

        EncodePace pace = await ReadAsync(profile.Id);

        Assert.Equal(
            [new EncodeWaitingLength(running.Id, TimeSpan.FromMinutes(31), done)],
            pace.Waiting.Where(each => each.Job.Equals(running.Id)));
    }

    [Fact(DisplayName = "the jobs finished since the moment asked with the profile asked for are answered with the length their recording wrote and the time from start to end")]
    public async Task TheJobsFinishedSinceTheMomentAskedAreAnsweredWithLengthAndTime()
    {
        (EncodeProfile profile, EncodeDestination destination) = await DefinedAsync();
        (EncodeProfile other, EncodeDestination elsewhere) = await DefinedAsync();
        EncodeJob recent = await JobAsync(profile, destination, EncodeJobStatus.Completed, TimeSpan.FromMinutes(60), Now.AddHours(-3), Now.AddHours(-2).AddMinutes(-30));
        EncodeJob atTheEdge = await JobAsync(profile, destination, EncodeJobStatus.Completed, TimeSpan.FromMinutes(30), Since.AddMinutes(-10), Since);
        EncodeJob tooOld = await JobAsync(profile, destination, EncodeJobStatus.Completed, TimeSpan.FromMinutes(30), Since.AddMinutes(-20), Since.AddSeconds(-1));
        EncodeJob failed = await JobAsync(profile, destination, EncodeJobStatus.Failed, TimeSpan.FromMinutes(30), Now.AddHours(-2), Now.AddHours(-1));
        EncodeJob madeOtherwise = await JobAsync(other, elsewhere, EncodeJobStatus.Completed, TimeSpan.FromMinutes(30), Now.AddHours(-2), Now.AddHours(-1));
        EncodeJobId[] ours = [recent.Id, atTheEdge.Id, tooOld.Id, failed.Id, madeOtherwise.Id];

        EncodePace pace = await ReadAsync(profile.Id);

        Assert.Equal(
            new[]
            {
                new EncodeFinishedPace(recent.Id, TimeSpan.FromMinutes(60), TimeSpan.FromMinutes(30)),
                new EncodeFinishedPace(atTheEdge.Id, TimeSpan.FromMinutes(30), TimeSpan.FromMinutes(10)),
            }.OrderBy(each => each.Job.Value),
            pace.Finished.Where(each => ours.Contains(each.Job)).OrderBy(each => each.Job.Value));
    }

    [Fact(DisplayName = "with no profile to ask after no finished job is answered")]
    public async Task WithNoProfileNoFinishedJobIsAnswered()
    {
        (EncodeProfile profile, EncodeDestination destination) = await DefinedAsync();
        await JobAsync(profile, destination, EncodeJobStatus.Completed, TimeSpan.FromMinutes(60), Now.AddHours(-3), Now.AddHours(-2));

        Assert.Empty((await ReadAsync(null)).Finished);
    }

    [Fact(DisplayName = "a job whose recording is no longer held is answered neither as waiting nor as finished")]
    public async Task AJobWhoseRecordingIsGoneIsNotAnswered()
    {
        (EncodeProfile profile, EncodeDestination destination) = await DefinedAsync();
        EncodeJob waiting = await JobAsync(profile, destination, EncodeJobStatus.Queued, null, null, null);
        EncodeJob finished = await JobAsync(profile, destination, EncodeJobStatus.Completed, null, Now.AddHours(-2), Now.AddHours(-1));

        EncodePace pace = await ReadAsync(profile.Id);

        Assert.DoesNotContain(pace.Waiting, each => each.Job.Equals(waiting.Id));
        Assert.DoesNotContain(pace.Finished, each => each.Job.Equals(finished.Id));
    }

    private async Task NothingElseRunsAsync()
    {
        await using AsyncServiceScope clearing = container.CreateAsyncScope();
        await clearing.ServiceProvider.GetRequiredService<CarinaDbContext>().Set<EncodeJob>()
            .Where(job => job.Status == EncodeJobStatus.Running)
            .ExecuteDeleteAsync(Cancel);
    }

    private async Task<EncodePace> ReadAsync(EncodeProfileId? madeWith)
    {
        await using AsyncServiceScope reading = container.CreateAsyncScope();

        return await reading.ServiceProvider.GetRequiredService<IEncodePaceReader>().ReadAsync(Since, madeWith, Cancel);
    }

    private async Task<EncodeJob> JobAsync(
        EncodeProfile profile,
        EncodeDestination destination,
        EncodeJobStatus status,
        TimeSpan? written,
        DateTime? startedAt,
        DateTime? endedAt,
        double? done = null)
    {
        RecordingId recordingId = written is { } length ? (await RecordedAsync(length)).Id : RecordingId.New();
        EncodeJob job = EncodeJob.Rehydrate(
            EncodeJobId.New(),
            recordingId,
            profile.Id,
            destination.Id,
            destination.OutputRoot,
            status,
            EncodeJob.FirstAttempt,
            Now.AddDays(-30),
            startedAt,
            endedAt,
            status is EncodeJobStatus.Failed
                ? new EncodeFailureDetail(EncodeFailure.FfmpegExitedNonZero, "it stopped", endedAt!.Value)
                : null,
            status is EncodeJobStatus.Completed ? EncodeFileName.Artefact(recordingId, profile.Id) : null,
            null,
            null,
            done is null ? null : new EncodeHeadway(done, null, Now.AddMinutes(-5)),
            null,
            null);

        await using AsyncServiceScope writing = container.CreateAsyncScope();
        await writing.ServiceProvider.GetRequiredService<IEncodeJobRepository>().AddAsync(job, Cancel);

        return job;
    }

    private async Task<Recording> RecordedAsync(TimeSpan written)
    {
        DateTime began = Now.AddDays(-30).AddMinutes(Interlocked.Increment(ref recordingsBegun));
        RecordingId id = RecordingId.New();
        Recording recording = Recording.Begin(
            id,
            null,
            new ProgrammeRef(new NetworkId(32736), new ServiceId(1024), new EventId(7101), began),
            Primary,
            RecordingFileName.For(id, ".m2ts"),
            began,
            began.Add(written),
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
            null,
            true);
        recording.Wrote(written);
        recording.Abort(began.Add(written));
        recording.Settle(RecordingOutcome.Complete, 1_200_000, began.Add(written));

        await using AsyncServiceScope context = container.CreateAsyncScope();
        context.ServiceProvider.GetRequiredService<CarinaDbContext>().Add(recording);
        await context.ServiceProvider.GetRequiredService<CarinaDbContext>().SaveChangesAsync(Cancel);

        return recording;
    }

    private async Task<(EncodeProfile, EncodeDestination)> DefinedAsync()
    {
        EncodeProfile profile = EncodeProfile.Define(
            EncodeProfileId.New(),
            new EncodeLabel("Viewing"),
            EncodeCodec.H264,
            EncodeResolution.Hd,
            Deinterlace.EveryFrame,
            new ConstantRateFactor(22),
            new ConstantQuantiser(25),
            Now.AddDays(-60));
        EncodeDestination destination = EncodeDestination.Define(
            EncodeDestinationId.New(),
            new EncodeLabel("Primary"),
            Primary,
            profile.Id,
            Now.AddDays(-60));

        await using AsyncServiceScope writing = container.CreateAsyncScope();
        await writing.ServiceProvider.GetRequiredService<IEncodeProfileRepository>().AddAsync(profile, Cancel);
        await writing.ServiceProvider.GetRequiredService<IEncodeDestinationRepository>().AddAsync(destination, Cancel);

        return (profile, destination);
    }
}
