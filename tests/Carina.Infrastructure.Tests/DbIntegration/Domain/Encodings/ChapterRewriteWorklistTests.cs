using Carina.Domain.Encodings;
using Carina.Domain.Recordings;
using Carina.Domain.Segments;
using Carina.Infrastructure.Persistence;
using Carina.Infrastructure.Tests.Fixtures.Encodings;

using Microsoft.EntityFrameworkCore;

using Microsoft.Extensions.DependencyInjection;

namespace Carina.Infrastructure.Tests.DbIntegration.Domain.Encodings;

[Collection(RepositoryDatabaseCollection.Name)]
[Trait("Category", "DbIntegration")]
public sealed class ChapterRewriteWorklistTests(RepositoryDatabase database) : IAsyncLifetime, IDisposable
{
    private const int Later = SegmentModelVersion.FirstNumber + 1;

    private const int InUse = SegmentModelVersion.FirstNumber + 2;

    private static readonly CancellationToken Cancel = CancellationToken.None;

    private static readonly DateTime Detected = EncodeHarness.Queued.AddHours(1);

    private static readonly DateTime Now = EncodeHarness.Queued.AddDays(2);

    private static readonly EncodeTimeline Timeline = new(TimeSpan.FromSeconds(3.2), TimeSpan.FromSeconds(0.5), TimeSpan.FromMinutes(30), TimeSpan.FromSeconds(1799.5));

    private readonly EncodeHarness harness = new();

    private readonly ServiceProvider container = database.Infrastructure();

    public async Task InitializeAsync()
    {
        await ClearAsync();

        await using AsyncServiceScope context = container.CreateAsyncScope();
        await Context(context).Database.ExecuteSqlAsync(
            $"""
            INSERT INTO segment_model_version (number, made_at)
            VALUES ({SegmentModelVersion.FirstNumber}, now()), ({Later}, now()), ({InUse}, now())
            ON CONFLICT DO NOTHING
            """,
            Cancel);
    }

    public async Task DisposeAsync()
    {
        await ClearAsync();
        await container.DisposeAsync();
    }

    public void Dispose() => harness.Dispose();

    [Fact(DisplayName = "BR-CD-010: an artefact awaits a comparison when the version kept with its chapters is not the one its recording was detected by, none kept included, or when its chapters were decided at another instant than its detection began, a later one from before the clock was set back included")]
    public async Task AnArtefactAwaitsAComparisonWhenItsChaptersMayNoLongerBeTheDetections()
    {
        EncodeJob byTheReader = await StandingAsync(Read(ChapterDetectorName.Ffmpeg, EncodeHarness.Started));
        EncodeJob unread = await StandingAsync(null);
        EncodeJob notDetectedThen = await StandingAsync(new ChapterReading(ChapterDetectorName.Segments, ChapterVerdict.NotAsked, 0, Detected.AddHours(1)));
        EncodeJob byALaterVersion = await StandingAsync(Segments(Later, Detected.AddHours(1)));
        EncodeJob byAnEarlierVersion = await StandingAsync(Segments(1, Detected.AddHours(1)), detectedBy: Later);
        EncodeJob byItsDetection = await StandingAsync(Segments(1, Detected));
        EncodeJob byItsLaterDetection = await StandingAsync(Segments(Later, Detected), detectedBy: Later);
        EncodeJob before = await StandingAsync(Segments(1, Detected.AddMinutes(-1)));
        EncodeJob beforeTheClockWasSetBack = await StandingAsync(Segments(1, Detected.AddMinutes(1)));
        EncodeJob notDetected = await StandingAsync(Read(ChapterDetectorName.Ffmpeg, EncodeHarness.Started), detectedBy: null);
        EncodeJob noTimeline = await StandingAsync(Read(ChapterDetectorName.Ffmpeg, EncodeHarness.Started), timed: false);

        IReadOnlyList<ChapterRewriteSubject> awaiting = await AwaitingAsync([]);

        Assert.Equal(
            new[] { byTheReader.Id, unread.Id, notDetectedThen.Id, byALaterVersion.Id, byAnEarlierVersion.Id, before.Id, beforeTheClockWasSetBack.Id }.Select(id => id.Wire).Order(StringComparer.Ordinal),
            awaiting.Select(subject => subject.Job.Id.Wire).Order(StringComparer.Ordinal));
        Assert.DoesNotContain(awaiting, subject => new[] { byItsDetection.Id, byItsLaterDetection.Id, notDetected.Id, noTimeline.Id }.Contains(subject.Job.Id));
        Assert.All(
            awaiting,
            subject => Assert.Equal(
                (subject.Job.RecordingId, subject.Job.Id.Equals(byAnEarlierVersion.Id) ? Later : SegmentModelVersion.FirstNumber),
                (subject.Detection.RecordingId, subject.Detection.ModelVersion)));
        Assert.All(awaiting, subject => Assert.Null(subject.LastRewrittenAt));
        Assert.Single(await AwaitingAsync([], atMost: 1));
        Assert.DoesNotContain(await AwaitingAsync([unread.Id]), subject => subject.Job.Id.Equals(unread.Id));
    }

    [Fact(DisplayName = "BR-CD-010: the version in use plays no part: an artefact compared with a detection by an earlier version is not compared again and again, and awaits once more when its recording is detected again")]
    public async Task TheVersionInUsePlaysNoPart()
    {
        EncodeJob standing = await StandingAsync(Read(ChapterDetectorName.Ffmpeg, EncodeHarness.Started));

        ChapterRewriteSubject first = Assert.Single(await AwaitingAsync([]));
        await ComparedAsync(first);

        Assert.Equal((standing.Id, SegmentModelVersion.FirstNumber), (first.Job.Id, first.Detection.ModelVersion));
        Assert.Equal(InUse, await NumberInUseAsync());
        Assert.Empty(await AwaitingAsync([]));

        await DetectAsync(standing.RecordingId, InUse, Detected.AddHours(2));
        ChapterRewriteSubject again = Assert.Single(await AwaitingAsync([]));
        await ComparedAsync(again);

        Assert.Equal((standing.Id, InUse), (again.Job.Id, again.Detection.ModelVersion));
        Assert.Empty(await AwaitingAsync([]));
    }

    [Fact(DisplayName = "BR-CD-010: the artefacts whose recordings were detected last are compared first, and chapters decided at the instant of the detection they stand for are not compared")]
    public async Task TheOnesDetectedLastAreComparedFirst()
    {
        EncodeJob first = await StandingAsync(null);
        EncodeJob last = await StandingAsync(null);
        EncodeJob between = await StandingAsync(null);
        await StandingAsync(Segments(SegmentModelVersion.FirstNumber, Detected));
        await DetectAsync(last.RecordingId, SegmentModelVersion.FirstNumber, Detected.AddMinutes(2));
        await DetectAsync(between.RecordingId, SegmentModelVersion.FirstNumber, Detected.AddMinutes(1));

        IReadOnlyList<ChapterRewriteSubject> awaiting = await AwaitingAsync([]);

        Assert.Equal([last.Id, between.Id, first.Id], awaiting.Select(subject => subject.Job.Id));
        Assert.Equal(last.Id, Assert.Single(await AwaitingAsync([], atMost: 1)).Job.Id);
    }

    [Fact(DisplayName = "BR-CD-010: an artefact whose recording was thrown away is not compared, though the detection of its recording is kept")]
    public async Task AnArtefactWithoutItsRecordingIsNotCompared()
    {
        EncodeJob kept = await StandingAsync(null);
        EncodeJob gone = await StandingAsync(null);

        await using (AsyncServiceScope throwing = container.CreateAsyncScope())
        {
            Assert.Equal(1, await Context(throwing).Set<Recording>().Where(recording => recording.Id == gone.RecordingId).ExecuteDeleteAsync(Cancel));
            Assert.Equal(1, await Context(throwing).Set<RecordingDetection>().CountAsync(detection => detection.RecordingId == gone.RecordingId, Cancel));
        }

        Assert.Equal(kept.Id, Assert.Single(await AwaitingAsync([])).Job.Id);
    }

    [Fact(DisplayName = "BR-CD-010: an artefact written again within the day is left out, and one written again before that says when")]
    public async Task AnArtefactWrittenAgainWithinTheDayIsLeftOut()
    {
        EncodeJob today = await StandingAsync(Read(ChapterDetectorName.Ffmpeg, EncodeHarness.Started));
        EncodeJob yesterday = await StandingAsync(Read(ChapterDetectorName.Ffmpeg, EncodeHarness.Started));
        EncodeJob abandoned = await StandingAsync(Read(ChapterDetectorName.Ffmpeg, EncodeHarness.Started));
        await RewrittenAsync(today, Now.AddHours(-1), EncodeScratchFate.BecameTheArtefact);
        await RewrittenAsync(yesterday, Now.AddDays(-1).AddMinutes(-1), EncodeScratchFate.BecameTheArtefact);
        await RewrittenAsync(abandoned, Now.AddHours(-1), EncodeScratchFate.Removed);

        IReadOnlyList<ChapterRewriteSubject> awaiting = await AwaitingAsync([]);

        Assert.DoesNotContain(awaiting, subject => subject.Job.Id.Equals(today.Id));
        Assert.Equal(Now.AddDays(-1).AddMinutes(-1), Assert.Single(awaiting, subject => subject.Job.Id.Equals(yesterday.Id)).LastRewrittenAt);
        Assert.Null(Assert.Single(awaiting, subject => subject.Job.Id.Equals(abandoned.Id)).LastRewrittenAt);
    }

    [Fact(DisplayName = "BR-CD-010: a recording a job of which is waiting or running is left until it ends, and a replaced artefact is never compared")]
    public async Task ARecordingWithAJobInHandIsLeftAlone()
    {
        EncodeJob standing = await StandingAsync(Read(ChapterDetectorName.Ffmpeg, EncodeHarness.Started));
        EncodeJob replaced = await StandingAsync(Read(ChapterDetectorName.Ffmpeg, EncodeHarness.Started));

        await using (AsyncServiceScope writing = container.CreateAsyncScope())
        {
            EncodeJob held = await Context(writing).Set<EncodeJob>().AsNoTracking().FirstAsync(job => job.Id == standing.Id, Cancel);
            await Jobs(writing).AddAsync(
                EncodeJob.Queue(EncodeJobId.New(), standing.RecordingId, held.ProfileId, held.DestinationId, EncodeHarness.Encodes, EncodeHarness.Queued),
                Cancel);
            await Context(writing).Set<EncodeJob>()
                .Where(job => job.Id == replaced.Id)
                .ExecuteUpdateAsync(set => set.SetProperty(job => job.ReplacedAt, EncodeHarness.Queued.AddHours(3)), Cancel);
        }

        Assert.Empty(await AwaitingAsync([]));
    }

    private static ChapterReading Read(ChapterDetectorName detector, DateTime at) => new(detector, ChapterVerdict.Marked, 0.1, at);

    private static ChapterReading Segments(int version, DateTime at) => new(ChapterDetectorName.Segments, ChapterVerdict.Marked, 0.1, at, version);

    private async Task<IReadOnlyList<ChapterRewriteSubject>> AwaitingAsync(IReadOnlyCollection<EncodeJobId> passedOver, int atMost = 64)
    {
        await using AsyncServiceScope context = container.CreateAsyncScope();

        return await ChapterRewrites(context).AwaitingAsync(Now - ChapterRewrite.OncePer, passedOver, atMost, Cancel);
    }

    private async Task<int> NumberInUseAsync()
    {
        await using AsyncServiceScope reading = container.CreateAsyncScope();

        return (await Versions(reading).InUseAsync(Cancel)).Number;
    }

    private async Task ComparedAsync(ChapterRewriteSubject subject)
    {
        await using AsyncServiceScope writing = container.CreateAsyncScope();
        EncodeJob held = (await Jobs(writing).FindAsync(subject.Job.Id, Cancel))!;
        held.Rechaptered(EncodeChapterChoice.Of(subject.Standing).Reading(subject.Detection.DetectedAt));
        await Jobs(writing).SaveAsync(held, Cancel);
    }

    private async Task RewrittenAsync(EncodeJob job, DateTime at, EncodeScratchFate fate)
    {
        EncodeScratchFile copy = EncodeScratchFile.Record(
            EncodeScratchFileId.New(),
            job.Id,
            EncodeScratchKind.ChapteredWork,
            EncodeHarness.Encodes,
            EncodeFileName.Chaptered(job.RecordingId, job.Id, job.Attempt, EncodeScratchFileId.New()),
            at.AddMinutes(-1));
        copy.Settle(fate, at);

        await using AsyncServiceScope writing = container.CreateAsyncScope();
        Context(writing).Add(copy);
        await Context(writing).SaveChangesAsync(Cancel);
    }

    private async Task<EncodeJob> StandingAsync(ChapterReading? chapters, int? detectedBy = SegmentModelVersion.FirstNumber, bool timed = true)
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
            EncodeJobStatus.Completed,
            EncodeJob.FirstAttempt,
            EncodeHarness.Queued,
            EncodeHarness.Started,
            EncodeHarness.Started.AddMinutes(30),
            null,
            EncodeFileName.Artefact(recording.Id, profile.Id),
            null,
            null,
            null,
            timed ? Timeline : null,
            chapters);

        await using (AsyncServiceScope writing = container.CreateAsyncScope())
        {
            await Recordings(writing).AddAsync(recording, Cancel);
            await Profiles(writing).AddAsync(profile, Cancel);
            await Destinations(writing).AddAsync(destination, Cancel);
            await Jobs(writing).AddAsync(job, Cancel);
        }

        if (detectedBy is { } version)
        {
            await DetectAsync(recording.Id, version, Detected);
        }

        return job;
    }

    private async Task DetectAsync(RecordingId recording, int version, DateTime at)
    {
        await using AsyncServiceScope writing = container.CreateAsyncScope();
        await Detections(writing).KeepAsync(
            RecordingDetection.Rehydrate(
                recording,
                version,
                SegmentDetectionState.Marked,
                [
                    new SegmentSpan(TimeSpan.Zero, TimeSpan.FromSeconds(300), SegmentKind.Programme, 0.9),
                    new SegmentSpan(TimeSpan.FromSeconds(300), TimeSpan.FromSeconds(360), SegmentKind.Break, 0.9),
                    new SegmentSpan(TimeSpan.FromSeconds(360), TimeSpan.FromMinutes(30), SegmentKind.Programme, 0.9),
                ],
                1 / 30d,
                [],
                2,
                at,
                at),
            Cancel);
    }

    private async Task ClearAsync()
    {
        await using AsyncServiceScope clearing = container.CreateAsyncScope();
        await Context(clearing).Set<EncodeChapter>().ExecuteDeleteAsync(Cancel);
        await Context(clearing).Set<EncodeScratchFile>().ExecuteDeleteAsync(Cancel);
        await Context(clearing).Set<EncodeJob>().ExecuteDeleteAsync(Cancel);
        await Context(clearing).Set<RecordingDetection>().ExecuteDeleteAsync(Cancel);
        await Context(clearing).Set<SegmentModelVersion>().Where(version => version.Number == Later || version.Number == InUse).ExecuteDeleteAsync(Cancel);
    }

    private static IChapterRewriteWorklist ChapterRewrites(AsyncServiceScope scope)
        => scope.ServiceProvider.GetRequiredService<IChapterRewriteWorklist>();

    private static IEncodeDestinationRepository Destinations(AsyncServiceScope scope)
        => scope.ServiceProvider.GetRequiredService<IEncodeDestinationRepository>();

    private static IEncodeJobRepository Jobs(AsyncServiceScope scope)
        => scope.ServiceProvider.GetRequiredService<IEncodeJobRepository>();

    private static IEncodeProfileRepository Profiles(AsyncServiceScope scope)
        => scope.ServiceProvider.GetRequiredService<IEncodeProfileRepository>();

    private static IRecordingDetectionRepository Detections(AsyncServiceScope scope)
        => scope.ServiceProvider.GetRequiredService<IRecordingDetectionRepository>();

    private static IRecordingRepository Recordings(AsyncServiceScope scope)
        => scope.ServiceProvider.GetRequiredService<IRecordingRepository>();

    private static ISegmentModelVersionRepository Versions(AsyncServiceScope scope)
        => scope.ServiceProvider.GetRequiredService<ISegmentModelVersionRepository>();

    private static CarinaDbContext Context(AsyncServiceScope scope)
        => scope.ServiceProvider.GetRequiredService<CarinaDbContext>();
}
