using Carina.Domain.Base;
using Carina.Domain.Channels;
using Carina.Domain.Programmes;
using Carina.Domain.Recordings;
using Carina.Domain.Reservations;
using Carina.Domain.Segments;
using Carina.Infrastructure.Persistence;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Carina.Infrastructure.Tests.DbIntegration.Domain.Segments;

[Collection(RepositoryDatabaseCollection.Name)]
[Trait("Category", "DbIntegration")]
public sealed class TrainingWorklistTests(RepositoryDatabase database) : IAsyncLifetime
{
    private readonly ServiceProvider container = database.Infrastructure();

    private static readonly DateTime Started = new(2033, 3, 1, 12, 0, 0, DateTimeKind.Utc);

    private static readonly TimeSpan HalfAnHour = TimeSpan.FromMinutes(30);

    private static readonly CancellationToken Cancel = CancellationToken.None;

    private static readonly ProgrammeGenre Anime = new(7, 0);

    private static readonly ProgrammeGenre AnimeFilm = new(6, 2);

    private static readonly ProgrammeGenre Drama = new(3, 0);

    private readonly List<RecordingId> ours = [];

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        Guid[] recordings = [.. ours.Select(recording => recording.Value)];

        await using (CarinaDbContext context = database.Open())
        {
            await context.Database.ExecuteSqlAsync($"DELETE FROM segment_extraction WHERE recording_id = ANY({recordings})", Cancel);
            await context.Database.ExecuteSqlAsync($"DELETE FROM recording WHERE id = ANY({recordings})", Cancel);
        }

        await container.DisposeAsync();
    }

    [Fact(DisplayName = "BR-CD-004: a round could read every recording read through to its end whose first genre is anime, those thrown away since included, and no other")]
    public async Task EveryAnimeRecordingReadThroughIsACandidate()
    {
        LearningExtraction kept = await KeepAsync(LearningExtractionState.Done, HalfAnHour, [Anime]);
        LearningExtraction thrownAway = await KeepAsync(LearningExtractionState.Done, TimeSpan.FromMinutes(24), [Anime, Drama], thrownAway: true);
        await KeepAsync(LearningExtractionState.Done, HalfAnHour, [Drama, Anime]);
        await KeepAsync(LearningExtractionState.Done, HalfAnHour, [AnimeFilm, Anime]);
        await KeepAsync(LearningExtractionState.Done, HalfAnHour, [Drama]);
        await KeepAsync(LearningExtractionState.Done, HalfAnHour, []);
        await KeepAsync(LearningExtractionState.Done, TimeSpan.Zero, [Anime]);
        await KeepAsync(LearningExtractionState.Partial, HalfAnHour, [Anime]);
        await KeepAsync(LearningExtractionState.Following, HalfAnHour, [Anime]);
        await KeepAsync(LearningExtractionState.Reading, HalfAnHour, [Anime]);
        await KeepAsync(LearningExtractionState.Waiting, HalfAnHour, [Anime]);
        await KeepAsync(LearningExtractionState.Failed, HalfAnHour, [Anime]);

        await using AsyncServiceScope reading = container.CreateAsyncScope();
        IReadOnlyList<LearningCandidate> candidates = await Worklist(reading).CandidatesAsync(Cancel);

        Assert.Equal(
            new[] { kept, thrownAway }.Select(record => new LearningCandidate(record.Programme.MemberAs(record.RecordingId), record.ReadThrough)),
            candidates.Where(candidate => ours.Contains(candidate.Recording.RecordingId)).OrderBy(candidate => candidate.Recording.StartedAt));
        Assert.Equal("架空の物語", candidates.Single(candidate => candidate.Recording.RecordingId.Equals(kept.RecordingId)).Recording.SeriesName);
    }

    private async Task<LearningExtraction> KeepAsync(
        LearningExtractionState state,
        TimeSpan readThrough,
        IReadOnlyList<ProgrammeGenre> genres,
        bool thrownAway = false)
    {
        Recording recording = Recorded(ours.Count, genres);
        ExtractionFailureDetail? failure = state is LearningExtractionState.Failed ? new ExtractionFailureDetail(ExtractionFailure.Other, "it stopped") : null;
        LearningExtraction record = LearningExtraction.Rehydrate(
            recording.Id,
            state,
            ExtractionVersion.Current,
            readThrough,
            [],
            null,
            failure,
            failure is null ? 0 : 1,
            ProgrammeCopy.Of(recording, null),
            recording.StartedAtActual,
            recording.StartedAtActual + HalfAnHour);
        ours.Add(recording.Id);

        await using AsyncServiceScope writing = container.CreateAsyncScope();
        await Extractions(writing).AddAsync(record, Cancel);

        if (!thrownAway)
        {
            await Recordings(writing).AddAsync(recording, Cancel);
        }

        return record;
    }

    private static Recording Recorded(int day, IReadOnlyList<ProgrammeGenre> genres)
    {
        RecordingId id = RecordingId.New();
        DateTime startedAt = Started.AddDays(day);
        Recording recording = Recording.Begin(
            id,
            null,
            new ProgrammeRef(new NetworkId(40_005), new ServiceId(60_005), new EventId(8_700 + day), startedAt),
            new OutputRoot("primary"),
            RecordingFileName.For(id, ".m2ts"),
            startedAt,
            startedAt + HalfAnHour,
            new ProgrammeSnapshot("架空の物語 #3", string.Empty, string.Empty, genres, startedAt, AudioMode.Stereo, ProgrammeSnapshot.SoundsUnannounced),
            null,
            BroadcastGroupRole.Standalone,
            startedAt);
        recording.Wrote(HalfAnHour);
        recording.Abort(startedAt + HalfAnHour);
        recording.Settle(RecordingOutcome.Complete, 3_400_000, startedAt + HalfAnHour);

        return recording;
    }

    private static ILearningExtractionRepository Extractions(AsyncServiceScope scope)
        => scope.ServiceProvider.GetRequiredService<ILearningExtractionRepository>();

    private static IRecordingRepository Recordings(AsyncServiceScope scope)
        => scope.ServiceProvider.GetRequiredService<IRecordingRepository>();

    private static ITrainingWorklist Worklist(AsyncServiceScope scope)
        => scope.ServiceProvider.GetRequiredService<ITrainingWorklist>();
}
