using Carina.Domain.Base;
using Carina.Domain.Channels;
using Carina.Domain.Programmes;
using Carina.Domain.Recordings;
using Carina.Domain.Reservations;
using Carina.Domain.Segments;
using Carina.Infrastructure.Persistence;
using Carina.TestSupport;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Carina.Infrastructure.Tests.DbIntegration.Domain.Segments;

[Trait("Category", "DbIntegration")]
public sealed class HearingWorklistTests(MigratedRepositoryDatabase database)
    : IClassFixture<MigratedRepositoryDatabase>, IAsyncLifetime
{
    private const string Model = "a-model";

    private static readonly DateTime Started = new(2026, 11, 3, 12, 0, 0, DateTimeKind.Utc);

    private static readonly TimeSpan HalfAnHour = TimeSpan.FromMinutes(30);

    private static readonly CancellationToken Cancel = CancellationToken.None;

    private readonly ServiceProvider container = database.Infrastructure();

    public async Task InitializeAsync()
    {
        await using AsyncServiceScope scope = container.CreateAsyncScope();
        await Context(scope).Set<RecordingDetection>().ExecuteDeleteAsync(Cancel);
        await Context(scope).Set<RecordingHearing>().ExecuteDeleteAsync(Cancel);
        await Context(scope).Set<LearningExtraction>().ExecuteDeleteAsync(Cancel);
        await Context(scope).Set<Recording>().ExecuteDeleteAsync(Cancel);
    }

    public async Task DisposeAsync() => await container.DisposeAsync();

    [Fact(DisplayName = "BR-CD-032: the recordings detected by the rules in use wait to be heard, the newest first, a page at a time and without those passed over")]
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

    [Fact(DisplayName = "BR-CD-032: a recording not detected, detected by earlier rules, still being read or thrown away does not wait to be heard")]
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

    [Theory(DisplayName = "BR-CD-032: the store gives a recording to be heard exactly when no hearing followed its detection by the rules and with the model in use, or a place could not be heard and was not tried again")]
    [InlineData(0, 0, Model, SegmentRules.Version, false, false)]
    [InlineData(0, 0, "another-model", SegmentRules.Version, false, true)]
    [InlineData(0, 0, Model, SegmentRules.Version - 1, false, true)]
    [InlineData(1, 0, Model, SegmentRules.Version, false, true)]
    [InlineData(-1, 0, Model, SegmentRules.Version, false, true)]
    [InlineData(0, 1, Model, SegmentRules.Version, false, true)]
    [InlineData(0, 1, Model, SegmentRules.Version, true, false)]
    [InlineData(1, 1, Model, SegmentRules.Version, true, true)]
    public async Task TheStoreGivesARecordingNoHearingFollowed(int minutesBetween, int failed, string model, int rulesVersion, bool tried, bool waits)
    {
        Recording recording = Recorded(Started);
        RecordingDetection detection = Detected(recording);
        await HoldAsync(recording, Record(recording), detection);
        await using AsyncServiceScope scope = container.CreateAsyncScope();

        Assert.Equal([recording.Id], await AwaitedAsync());

        await Words(scope).FinishAsync(RecordingHearing.Finished(recording.Id, detection.DetectedAt.AddMinutes(-minutesBetween), Model, [], failed, Started.AddHours(3)), Cancel);
        await Context(scope).Database.ExecuteSqlAsync($"UPDATE segment_hearing SET rules_version = {rulesVersion}", Cancel);

        RecordingHearing hearing = (await Words(scope).FindHearingAsync(recording.Id, Cancel))!;
        RecordingId[] awaited = await AwaitedAsync(model, tried: tried ? [recording.Id] : []);

        Assert.Equal((waits, waits), (RecordingHearing.IsAwaited(detection, hearing, MadeUpSpeechModels.InUse(model), tried), awaited.Contains(recording.Id)));

        SpeechModelInUse inItsPlace = MadeUpSpeechModels.InUse(model, isChosen: false);

        Assert.False(RecordingHearing.IsAwaited(detection, hearing, inItsPlace, tried));
        Assert.Empty(await AwaitedAsync(inUse: inItsPlace, tried: tried ? [recording.Id] : []));
    }

    [Fact(DisplayName = "BR-CD-032, BR-CD-039: while the model chosen has not come, the store gives the one in its place only recordings no model has finished")]
    public async Task TheModelInItsPlaceIsGivenOnlyWhatNoModelFinished()
    {
        Recording finished = Recorded(Started);
        Recording never = Recorded(Started.AddDays(1));
        await HoldAsync(finished, Record(finished), Detected(finished));
        await HoldAsync(never, Record(never), Detected(never));
        await using AsyncServiceScope scope = container.CreateAsyncScope();
        await Words(scope).FinishAsync(RecordingHearing.Finished(finished.Id, Started, "another-model", [], 0, Started.AddHours(3)), Cancel);

        Assert.Equal([never.Id], await AwaitedAsync(inUse: MadeUpSpeechModels.InUse(Model, isChosen: false)));
        Assert.Equal([never.Id, finished.Id], await AwaitedAsync());
    }

    [Fact(DisplayName = "BR-CD-002, BR-CD-032: what was heard is kept once for each place and model, words and silence alike, and stays when the recording is thrown away")]
    public async Task WhatWasHeardStays()
    {
        Recording recording = Recorded(Started);
        await HoldAsync(recording, Record(recording), Detected(recording));
        PlaceToHear place = new(TimeSpan.FromSeconds(600.0000001), TimeSpan.FromSeconds(615.25), PlaceToHearReason.InAdverts);
        PlaceToHear silent = new(TimeSpan.FromSeconds(615.25), TimeSpan.FromSeconds(630), PlaceToHearReason.InAdverts);
        await using AsyncServiceScope scope = container.CreateAsyncScope();

        await Words(scope).KeepAsync(HeardWords.Of(recording.Id, place, Model, "前の声", Started), Cancel);
        await Words(scope).KeepAsync(HeardWords.Of(recording.Id, place, Model, "後の声", Started.AddMinutes(1)), Cancel);
        await Words(scope).KeepAsync(HeardWords.Of(recording.Id, place, "another-model", "別の声", Started), Cancel);
        await Words(scope).KeepAsync(HeardWords.Of(recording.Id, silent, Model, string.Empty, Started), Cancel);
        await Context(scope).Set<Recording>().ExecuteDeleteAsync(Cancel);

        IReadOnlyList<HeardWords> heard = await Words(scope).ListAsync(recording.Id, Cancel);

        Assert.Equal(["別の声", "後の声", ""], heard.Select(words => words.Text));
        Assert.True(heard[0].Place.Is(place) && heard[1].Place.Is(place) && heard[2].Place.Is(silent));
        Assert.Empty(await Words(scope).ListAsync(RecordingId.New(), Cancel));
    }

    [Fact(DisplayName = "BR-CD-032: the end of a hearing is kept once for each recording, the latest standing")]
    public async Task TheLatestHearingStands()
    {
        RecordingId id = RecordingId.New();
        await using AsyncServiceScope scope = container.CreateAsyncScope();

        Assert.Null(await Words(scope).FindHearingAsync(id, Cancel));

        await Words(scope).FinishAsync(RecordingHearing.Finished(id, Started, Model, [], 0, Started), Cancel);
        HeardWords words = HeardWords.Of(id, new PlaceToHear(TimeSpan.FromSeconds(600), TimeSpan.FromSeconds(615), PlaceToHearReason.InAdverts), "another-model", "声", Started.AddSeconds(45));
        await Words(scope).FinishAsync(RecordingHearing.Finished(id, Started.AddSeconds(30), "another-model", [words], 3, Started.AddMinutes(1)), Cancel);

        RecordingHearing kept = (await Words(scope).FindHearingAsync(id, Cancel))!;

        Assert.Equal((SegmentRules.Version, "another-model", (DateTime?)Started.AddMinutes(1), Started.AddMinutes(1)), (kept.RulesVersion, kept.Model, kept.WordsAt, kept.FinishedAt));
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

    private async Task<RecordingId[]> AwaitedAsync(string model = Model, int skip = 0, int atMost = 10, RecordingId[]? passedOver = null, RecordingId[]? tried = null, SpeechModelInUse? inUse = null)
    {
        await using AsyncServiceScope scope = container.CreateAsyncScope();
        IReadOnlyList<AwaitedHearing> awaited = await scope.ServiceProvider.GetRequiredService<IHearingWorklist>().AwaitingAsync(inUse ?? MadeUpSpeechModels.InUse(model), passedOver ?? [], tried ?? [], skip, atMost, Cancel);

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

    private static IHeardWordsRepository Words(AsyncServiceScope scope)
        => scope.ServiceProvider.GetRequiredService<IHeardWordsRepository>();
}
