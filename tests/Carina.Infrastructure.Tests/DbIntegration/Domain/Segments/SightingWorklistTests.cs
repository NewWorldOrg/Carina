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

[Trait("Category", "DbIntegration")]
public sealed class SightingWorklistTests(MigratedRepositoryDatabase database)
    : IClassFixture<MigratedRepositoryDatabase>, IAsyncLifetime
{
    private static readonly DateTime Started = new(2026, 11, 3, 12, 0, 0, DateTimeKind.Utc);

    private static readonly TimeSpan HalfAnHour = TimeSpan.FromMinutes(30);

    private static readonly CancellationToken Cancel = CancellationToken.None;

    private readonly ServiceProvider container = database.Infrastructure();

    public async Task InitializeAsync()
    {
        await using AsyncServiceScope scope = container.CreateAsyncScope();
        await Context(scope).Set<RecordingDetection>().ExecuteDeleteAsync(Cancel);
        await Context(scope).Set<RecordingSighting>().ExecuteDeleteAsync(Cancel);
        await Context(scope).Set<LearningExtraction>().ExecuteDeleteAsync(Cancel);
        await Context(scope).Set<Recording>().ExecuteDeleteAsync(Cancel);
    }

    public async Task DisposeAsync() => await container.DisposeAsync();

    [Fact(DisplayName = "BR-CD-037: the recordings detected by the rules in use wait to be looked at, the newest first, a page at a time and without those passed over")]
    public async Task TheNewestWaitFirst()
    {
        Recording[] recorded = [.. Enumerable.Range(0, 4).Select(day => Recorded(Started.AddDays(day)))];

        foreach (Recording recording in recorded)
        {
            await HoldAsync(recording, Record(recording), Detected(recording));
        }

        Assert.Equal([recorded[3].Id, recorded[2].Id], await AwaitedAsync(atMost: 2));
        Assert.Equal([recorded[1].Id, recorded[0].Id], await AwaitedAsync(skip: 2));
        Assert.Equal([recorded[3].Id, recorded[1].Id, recorded[0].Id], await AwaitedAsync(passedOver: [recorded[2].Id]));
    }

    [Fact(DisplayName = "BR-CD-037: a recording not detected, detected by earlier rules, still being read or thrown away does not wait to be looked at")]
    public async Task OnlyADetectedRecordingWaits()
    {
        Recording undetected = Recorded(Started);
        Recording earlier = Recorded(Started.AddDays(1));
        Recording reading = Recorded(Started.AddDays(2));
        Recording gone = Recorded(Started.AddDays(3));
        await HoldAsync(undetected, Record(undetected), null);
        await HoldAsync(earlier, Record(earlier), Detected(earlier, SegmentRules.Version - 1));
        await HoldAsync(reading, Record(reading, LearningExtractionState.Reading), Detected(reading));
        await HoldAsync(null, Record(gone), Detected(gone));

        Assert.Empty(await AwaitedAsync());
    }

    [Theory(DisplayName = "BR-CD-037: the store gives a recording to be looked at exactly when no look followed its detection by the rules and with the reader in use, or a place could not be read and was not tried again")]
    [InlineData(0, 0, SponsorLetters.Version, SegmentRules.Version, false, false)]
    [InlineData(0, 0, SponsorLetters.Version + 1, SegmentRules.Version, false, true)]
    [InlineData(0, 0, SponsorLetters.Version, SegmentRules.Version - 1, false, true)]
    [InlineData(1, 0, SponsorLetters.Version, SegmentRules.Version, false, true)]
    [InlineData(-1, 0, SponsorLetters.Version, SegmentRules.Version, false, true)]
    [InlineData(0, 1, SponsorLetters.Version, SegmentRules.Version, false, true)]
    [InlineData(0, 1, SponsorLetters.Version, SegmentRules.Version, true, false)]
    [InlineData(1, 1, SponsorLetters.Version, SegmentRules.Version, true, true)]
    public async Task TheStoreGivesARecordingNoLookFollowed(int minutesBetween, int failed, int reader, int rulesVersion, bool tried, bool waits)
    {
        Recording recording = Recorded(Started);
        RecordingDetection detection = Detected(recording);
        await HoldAsync(recording, Record(recording), detection);
        await using AsyncServiceScope scope = container.CreateAsyncScope();

        Assert.Equal([recording.Id], await AwaitedAsync());

        await Sightings(scope).FinishAsync(RecordingSighting.Finished(recording.Id, detection.DetectedAt.AddMinutes(-minutesBetween), [], failed, Started.AddHours(3)), Cancel);
        await Context(scope).Database.ExecuteSqlAsync($"UPDATE segment_sighting SET rules_version = {rulesVersion}", Cancel);

        RecordingSighting sighting = (await Sightings(scope).FindFinishedAsync(recording.Id, Cancel))!;
        RecordingId[] awaited = await AwaitedAsync(reader, tried: tried ? [recording.Id] : []);

        Assert.Equal((waits, waits), (RecordingSighting.IsAwaited(detection, sighting, reader, tried), awaited.Contains(recording.Id)));
    }

    [Fact(DisplayName = "BR-CD-002, BR-CD-037: what was seen is kept once for each place and version of the reader, and stays when the recording is thrown away")]
    public async Task WhatWasSeenStays()
    {
        Recording recording = Recorded(Started);
        await HoldAsync(recording, Record(recording), Detected(recording));
        PlaceToSee place = new(TimeSpan.FromSeconds(600.0000001), TimeSpan.FromSeconds(615.25));
        PlaceToSee next = new(TimeSpan.FromSeconds(615.25), TimeSpan.FromSeconds(630));
        await using AsyncServiceScope scope = container.CreateAsyncScope();

        await Sightings(scope).KeepAsync(SponsorSighting.Of(recording.Id, place, 1, false, Started), Cancel);
        await Sightings(scope).KeepAsync(SponsorSighting.Of(recording.Id, place, 1, true, Started.AddMinutes(1)), Cancel);
        await Sightings(scope).KeepAsync(SponsorSighting.Of(recording.Id, place, 2, false, Started), Cancel);
        await Sightings(scope).KeepAsync(SponsorSighting.Of(recording.Id, next, 1, false, Started), Cancel);
        await Context(scope).Set<Recording>().ExecuteDeleteAsync(Cancel);

        IReadOnlyList<SponsorSighting> seen = await Sightings(scope).ListAsync(recording.Id, Cancel);

        Assert.Equal([(1, true, Started.AddMinutes(1)), (2, false, Started), (1, false, Started)], seen.Select(one => (one.ReaderVersion, one.ShowsSponsors, one.SeenAt)));
        Assert.True(seen[0].Place.Is(place) && seen[1].Place.Is(place) && seen[2].Place.Is(next));
        Assert.Empty(await Sightings(scope).ListAsync(RecordingId.New(), Cancel));
    }

    [Fact(DisplayName = "BR-CD-037: the end of a look is kept once for each recording, the latest standing")]
    public async Task TheLatestLookStands()
    {
        RecordingId id = RecordingId.New();
        SponsorSighting shown = SponsorSighting.Of(id, new PlaceToSee(TimeSpan.FromSeconds(600), TimeSpan.FromSeconds(615)), SponsorLetters.Version, true, Started.AddMinutes(1));
        await using AsyncServiceScope scope = container.CreateAsyncScope();

        Assert.Null(await Sightings(scope).FindFinishedAsync(id, Cancel));

        await Sightings(scope).FinishAsync(RecordingSighting.Finished(id, Started, [], 0, Started), Cancel);
        await Sightings(scope).FinishAsync(RecordingSighting.Finished(id, Started.AddSeconds(30), [shown], 3, Started.AddMinutes(2)), Cancel);

        RecordingSighting kept = (await Sightings(scope).FindFinishedAsync(id, Cancel))!;

        Assert.Equal((SegmentRules.Version, SponsorLetters.Version, (DateTime?)Started.AddMinutes(2), Started.AddMinutes(2)), (kept.RulesVersion, kept.ReaderVersion, kept.LettersAt, kept.FinishedAt));
        Assert.Equal((Started.AddSeconds(30), 3), (kept.DetectedAt, kept.FailedPlaces));
    }

    private async Task HoldAsync(Recording? recording, LearningExtraction record, RecordingDetection? detection)
    {
        await using AsyncServiceScope scope = container.CreateAsyncScope();

        if (recording is not null)
        {
            await Recordings(scope).AddAsync(recording, Cancel);
        }

        await Extractions(scope).AddAsync(record, Cancel);

        if (detection is not null)
        {
            await Detections(scope).KeepAsync(detection, Cancel);
        }
    }

    private async Task<RecordingId[]> AwaitedAsync(int reader = SponsorLetters.Version, int skip = 0, int atMost = 10, RecordingId[]? passedOver = null, RecordingId[]? tried = null)
    {
        await using AsyncServiceScope scope = container.CreateAsyncScope();
        IReadOnlyList<AwaitedSighting> awaited = await scope.ServiceProvider.GetRequiredService<ISightingWorklist>().AwaitingAsync(reader, passedOver ?? [], tried ?? [], skip, atMost, Cancel);

        Assert.All(awaited, one => Assert.Equal((one.Recording.Id, Started.AddHours(2)), (one.Record.RecordingId, one.DetectedAt)));

        return [.. awaited.Select(one => one.Recording.Id)];
    }

    private static LearningExtraction Record(Recording recording, LearningExtractionState state = LearningExtractionState.Done)
        => LearningExtraction.Rehydrate(
            recording.Id,
            state,
            ExtractionVersion.Current,
            HalfAnHour,
            [],
            null,
            null,
            0,
            ProgrammeCopy.Of(recording, null),
            Started,
            Started + HalfAnHour,
            Started.AddHours(1));

    private static RecordingDetection Detected(Recording recording, int rulesVersion = SegmentRules.Version)
        => RecordingDetection.Rehydrate(
            recording.Id,
            SegmentModelVersion.FirstNumber,
            SegmentDetectionState.NothingFound,
            [new SegmentSpan(TimeSpan.Zero, HalfAnHour, SegmentKind.Programme, 1)],
            0,
            [],
            ExtractionVersion.Current.Number,
            Started,
            Started.AddHours(2),
            rulesVersion);

    private static Recording Recorded(DateTime started)
    {
        RecordingId id = RecordingId.New();
        Recording recording = Recording.Begin(
            id,
            null,
            new ProgrammeRef(new NetworkId(40_006), new ServiceId(60_006), new EventId(8_600), started),
            new OutputRoot("primary"),
            RecordingFileName.For(id, ".m2ts"),
            started,
            started + HalfAnHour,
            new ProgrammeSnapshot("架空の物語", string.Empty, string.Empty, [], started, AudioMode.Stereo, ProgrammeSnapshot.SoundsUnannounced),
            null,
            BroadcastGroupRole.Standalone,
            started);
        recording.Wrote(HalfAnHour);
        recording.Abort(started + HalfAnHour);
        recording.Settle(RecordingOutcome.Complete, 3_400_000, started + HalfAnHour);

        return recording;
    }

    private static CarinaDbContext Context(AsyncServiceScope scope)
        => scope.ServiceProvider.GetRequiredService<CarinaDbContext>();

    private static IRecordingDetectionRepository Detections(AsyncServiceScope scope)
        => scope.ServiceProvider.GetRequiredService<IRecordingDetectionRepository>();

    private static ILearningExtractionRepository Extractions(AsyncServiceScope scope)
        => scope.ServiceProvider.GetRequiredService<ILearningExtractionRepository>();

    private static IRecordingRepository Recordings(AsyncServiceScope scope)
        => scope.ServiceProvider.GetRequiredService<IRecordingRepository>();

    private static ISponsorSightingRepository Sightings(AsyncServiceScope scope)
        => scope.ServiceProvider.GetRequiredService<ISponsorSightingRepository>();
}
