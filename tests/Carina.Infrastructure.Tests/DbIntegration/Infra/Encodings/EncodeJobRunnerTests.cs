using Carina.Domain.Encodings;
using Carina.Domain.Machines;
using Carina.Domain.Recordings;
using Carina.Domain.Segments;
using Carina.Infrastructure.Encodings;
using Carina.Infrastructure.Persistence;
using Carina.Infrastructure.Tests.Fixtures.Encodings;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Npgsql;

namespace Carina.Infrastructure.Tests.DbIntegration.Infra.Encodings;

[Collection(RepositoryDatabaseCollection.Name)]
[Trait("Category", "DbIntegration")]
public sealed class EncodeJobRunnerTests(RepositoryDatabase database) : IAsyncLifetime
{
    private const int InUse = SegmentModelVersion.FirstNumber + 1;

    private static readonly CancellationToken Cancel = CancellationToken.None;

    private static readonly DateTime Detected = EncodeHarness.Queued.AddMinutes(-10);

    private readonly ServiceProvider container = database.Infrastructure();

    public Task InitializeAsync() => ClearAsync();

    public async Task DisposeAsync()
    {
        await ClearAsync();
        await container.DisposeAsync();
    }

    [Fact(DisplayName = "a job whose programme fails leaves the recording's row exactly as it was")]
    public async Task AJobWhoseProgrammeFailsLeavesTheRecordingRowAsItWas()
    {
        using var harness = new EncodeHarness();
        harness.Standing("""
            echo "$destination: Invalid data found when processing input" >&2
            exit 187
            """);
        (Recording recording, EncodeJob written) = await LedgerAsync(harness);
        string before = await RowAsync(recording.Id);

        await using ServiceProvider standingIn = StandingIn(harness);
        await using AsyncServiceScope running = standingIn.CreateAsyncScope();
        EncodeJob job = (await Jobs(running).FindAsync(written.Id, Cancel))!;

        EncodeJobStatus ended = await Runner(running).RunAsync(job, Cancel);

        Assert.Equal(EncodeJobStatus.Failed, ended);
        Assert.Equal(before, await RowAsync(recording.Id));
    }

    [Fact(DisplayName = "a job refused before its programme starts leaves the recording's row exactly as it was")]
    public async Task AJobRefusedBeforeItsProgrammeStartsLeavesTheRecordingRowAsItWas()
    {
        using var harness = new EncodeHarness();
        harness.Standing("exit 0");
        harness.Heads.Reading = SourceHeadReading.Read(MeasuredHeads.Start, MeasuredHeads.Start + TimeSpan.FromSeconds(9));
        (Recording recording, EncodeJob written) = await LedgerAsync(harness);
        string before = await RowAsync(recording.Id);

        await using ServiceProvider standingIn = StandingIn(harness);
        await using AsyncServiceScope running = standingIn.CreateAsyncScope();
        EncodeJob job = (await Jobs(running).FindAsync(written.Id, Cancel))!;

        EncodeJobStatus ended = await Runner(running).RunAsync(job, Cancel);

        Assert.Equal(EncodeJobStatus.Failed, ended);
        Assert.Equal(EncodeFailure.HeadTooFar, job.Failure!.Failure);
        Assert.Equal(before, await RowAsync(recording.Id));
    }

    [Fact(DisplayName = "a job called off while it runs leaves the recording's row exactly as it was")]
    public async Task AJobCalledOffWhileItRunsLeavesTheRecordingRowAsItWas()
    {
        using var harness = new EncodeHarness();
        harness.Standing("exit 187");
        (Recording recording, EncodeJob written) = await LedgerAsync(harness);
        string before = await RowAsync(recording.Id);

        await using ServiceProvider standingIn = StandingIn(harness);
        await using AsyncServiceScope running = standingIn.CreateAsyncScope();
        EncodeJob job = (await Jobs(running).FindAsync(written.Id, Cancel))!;

        await using (AsyncServiceScope callingOff = container.CreateAsyncScope())
        {
            IEncodeJobRepository jobs = Jobs(callingOff);
            EncodeJob held = (await jobs.FindAsync(written.Id, Cancel))!;
            held.Cancel(harness.Clock.GetUtcNow().UtcDateTime);
            await jobs.SaveAsync(held, Cancel);
        }

        Exception? ended = await Record.ExceptionAsync(() => Runner(running).RunAsync(job, Cancel));

        Assert.IsType<EncodeJobMovedMeanwhileException>(ended);
        Assert.Equal(before, await RowAsync(recording.Id));

        await using AsyncServiceScope reading = container.CreateAsyncScope();
        Assert.Equal(
            EncodeJobStatus.Cancelled,
            (await Jobs(reading).FindAsync(written.Id, Cancel))!.Status);
    }

    [Fact(DisplayName = "BR-CD-010: a recording whose detection was made by a version older than the one in use is encoded with that detection's chapters, and its artefact is compared once when the recording is detected again, not before and not twice")]
    public async Task ARecordingDetectedByAnOlderVersionIsEncodedWithThatDetectionsChapters()
    {
        using var harness = new EncodeHarness();
        harness.Standing("printf 'the picture' > \"$destination\"");
        (Recording recording, EncodeJob written) = await LedgerAsync(harness);
        await KeepTwoVersionsAsync();
        await DetectAsync(recording, SegmentModelVersion.FirstNumber, Detected);
        await using ServiceProvider standingIn = StandingIn(harness);

        Assert.Equal(EncodeJobStatus.Completed, await RunAsync(standingIn, written.Id));

        await using (AsyncServiceScope reading = container.CreateAsyncScope())
        {
            EncodeJob made = (await Jobs(reading).FindAsync(written.Id, Cancel))!;
            Assert.Equal(InUse, (await Versions(reading).InUseAsync(Cancel)).Number);
            Assert.Equal(
                (ChapterDetectorName.Segments, ChapterVerdict.Marked, SegmentModelVersion.FirstNumber),
                (made.Chapters!.Detector, made.Chapters.Verdict, made.Chapters.ModelVersion));
            Assert.NotNull(made.Timeline);
            Assert.Equal(
                [
                    (TimeSpan.Zero, TimeSpan.FromSeconds(3), ChapterKind.Programme),
                    (TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(6.25), ChapterKind.Break),
                    (TimeSpan.FromSeconds(6.25), EncodeHarness.Whole, ChapterKind.Programme),
                ],
                (await Chapters(reading).ListForJobAsync(written.Id, Cancel)).Select(chapter => (chapter.StartsAt, chapter.EndsAt, chapter.Kind)));
        }

        Assert.Equal(0, (await CompareAsync(standingIn)).Read);

        await DetectAsync(recording, InUse, EncodeHarness.Started);

        ChapterRewriteRound again = await CompareAsync(standingIn);
        Assert.Equal((1, 1), (again.Read, again.AsCarried));
        Assert.Equal(0, (await CompareAsync(standingIn)).Read);
    }

    [Theory(DisplayName = "BR-CD-010: a detection begun before the encoder read the one it embedded, before the job too, but kept after that, is still compared with the artefact")]
    [InlineData(-0.5)]
    [InlineData(0)]
    [InlineData(0.5)]
    public async Task ADetectionKeptRightAfterTheEncoderReadIsComparedToo(double afterTheJobStarted)
    {
        using var harness = new EncodeHarness();
        harness.Standing("printf 'the picture' > \"$destination\"");
        (Recording recording, EncodeJob written) = await LedgerAsync(harness);
        await KeepTwoVersionsAsync();
        await DetectAsync(recording, SegmentModelVersion.FirstNumber, Detected);
        await using ServiceProvider standingIn = StandingIn(harness);

        Assert.Equal(EncodeJobStatus.Completed, await RunAsync(standingIn, written.Id));
        Assert.Equal(0, (await CompareAsync(standingIn)).Read);

        await DetectAsync(recording, SegmentModelVersion.FirstNumber, EncodeHarness.Started.AddSeconds(afterTheJobStarted));

        ChapterRewriteRound again = await CompareAsync(standingIn);
        Assert.Equal((1, 1), (again.Read, again.AsCarried));
        Assert.Equal(0, (await CompareAsync(standingIn)).Read);
    }

    private async Task<(Recording Recording, EncodeJob Job)> LedgerAsync(
        EncodeHarness harness,
        int attempt = EncodeJob.FirstAttempt,
        RunningProgramme? programme = null)
    {
        Recording recording = harness.Recorded();
        EncodeProfile profile = harness.Defined();
        EncodeDestination destination = EncodeDestination.Define(
            EncodeDestinationId.New(),
            new EncodeLabel("Shelf"),
            EncodeHarness.Encodes,
            profile.Id,
            EncodeHarness.Queued);
        EncodeJob job = EncodeJob.Rehydrate(
            EncodeJobId.New(),
            recording.Id,
            profile.Id,
            destination.Id,
            EncodeHarness.Encodes,
            EncodeJobStatus.Running,
            attempt,
            EncodeHarness.Queued,
            EncodeHarness.Started,
            null,
            null,
            null,
            null,
            programme,
            null,
            null,
            null);

        await using AsyncServiceScope writing = container.CreateAsyncScope();
        await Recordings(writing).AddAsync(recording, Cancel);
        await Profiles(writing).AddAsync(profile, Cancel);
        await Destinations(writing).AddAsync(destination, Cancel);
        await Jobs(writing).AddAsync(job, Cancel);

        return (recording, job);
    }

    private ServiceProvider StandingIn(EncodeHarness harness) => database.Infrastructure(harness.StandIn);

    private async Task KeepTwoVersionsAsync()
    {
        await using AsyncServiceScope writing = container.CreateAsyncScope();
        await Context(writing).Database.ExecuteSqlAsync(
            $"INSERT INTO segment_model_version (number, made_at) VALUES ({SegmentModelVersion.FirstNumber}, now()), ({InUse}, now()) ON CONFLICT DO NOTHING",
            Cancel);
    }

    private async Task DetectAsync(Recording recording, int version, DateTime at)
    {
        await using AsyncServiceScope writing = container.CreateAsyncScope();
        await Detections(writing).KeepAsync(
            RecordingDetection.Rehydrate(
                recording.Id,
                version,
                SegmentDetectionState.Marked,
                [
                    new SegmentSpan(TimeSpan.Zero, TimeSpan.FromSeconds(3), SegmentKind.Programme, 1),
                    new SegmentSpan(TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(6.25), SegmentKind.Break, 1),
                    new SegmentSpan(TimeSpan.FromSeconds(6.25), EncodeHarness.Whole, SegmentKind.Programme, 1),
                ],
                0.325,
                [],
                2,
                at,
                at),
            Cancel);
    }

    private static async Task<EncodeJobStatus> RunAsync(ServiceProvider standingIn, EncodeJobId id)
    {
        await using AsyncServiceScope running = standingIn.CreateAsyncScope();

        return await Runner(running).RunAsync((await Jobs(running).FindAsync(id, Cancel))!, Cancel);
    }

    private static async Task<ChapterRewriteRound> CompareAsync(ServiceProvider standingIn)
    {
        await using AsyncServiceScope comparing = standingIn.CreateAsyncScope();

        return await comparing.ServiceProvider.GetRequiredService<ArtefactChapterRewrites>()
            .RewriteAsync(4, [], _ => Task.FromResult(true), Cancel);
    }

    private static EncodeJobRunner Runner(AsyncServiceScope scope)
        => scope.ServiceProvider.GetRequiredService<EncodeJobRunner>();

    private async Task<string> RowAsync(RecordingId id)
    {
        await using AsyncServiceScope reading = container.CreateAsyncScope();
        var connection = (NpgsqlConnection)Context(reading).Database.GetDbConnection();
        await connection.OpenAsync(Cancel);

        await using var asking = new NpgsqlCommand(
            "SELECT xmin::text || ' ' || to_jsonb(recording)::text FROM recording WHERE id = @id",
            connection);
        asking.Parameters.AddWithValue("id", id.Value);

        return (string)(await asking.ExecuteScalarAsync(Cancel))!;
    }

    private async Task ClearAsync()
    {
        await using AsyncServiceScope clearing = container.CreateAsyncScope();
        await Context(clearing).Set<EncodeChapter>().ExecuteDeleteAsync(Cancel);
        await Context(clearing).Set<EncodeScratchFile>().ExecuteDeleteAsync(Cancel);
        await Context(clearing).Set<EncodeJob>().ExecuteDeleteAsync(Cancel);
        await Context(clearing).Set<RecordingDetection>().ExecuteDeleteAsync(Cancel);
        await Context(clearing).Set<SegmentModelVersion>().Where(version => version.Number == InUse).ExecuteDeleteAsync(Cancel);
    }

    private static IEncodeChapterRepository Chapters(AsyncServiceScope scope)
        => scope.ServiceProvider.GetRequiredService<IEncodeChapterRepository>();

    private static IRecordingDetectionRepository Detections(AsyncServiceScope scope)
        => scope.ServiceProvider.GetRequiredService<IRecordingDetectionRepository>();

    private static IEncodeDestinationRepository Destinations(AsyncServiceScope scope)
        => scope.ServiceProvider.GetRequiredService<IEncodeDestinationRepository>();

    private static IEncodeJobRepository Jobs(AsyncServiceScope scope)
        => scope.ServiceProvider.GetRequiredService<IEncodeJobRepository>();

    private static IEncodeProfileRepository Profiles(AsyncServiceScope scope)
        => scope.ServiceProvider.GetRequiredService<IEncodeProfileRepository>();

    private static IRecordingRepository Recordings(AsyncServiceScope scope)
        => scope.ServiceProvider.GetRequiredService<IRecordingRepository>();

    private static ISegmentModelVersionRepository Versions(AsyncServiceScope scope)
        => scope.ServiceProvider.GetRequiredService<ISegmentModelVersionRepository>();

    private static CarinaDbContext Context(AsyncServiceScope scope)
        => scope.ServiceProvider.GetRequiredService<CarinaDbContext>();
}
