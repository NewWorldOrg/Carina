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
public sealed class DetectionWorklistTests(MigratedRepositoryDatabase database)
    : IClassFixture<MigratedRepositoryDatabase>, IAsyncLifetime
{
    private const int Earlier = SegmentModelVersion.FirstNumber;

    private const int InUse = Earlier + 1;

    private const int Later = InUse + 1;

    private const int Rules = SegmentRules.Version;

    private static readonly DateTime Started = new(2026, 11, 3, 12, 0, 0, DateTimeKind.Utc);

    private static readonly DateTime Matched = Started.AddHours(1);

    private static readonly TimeSpan HalfAnHour = TimeSpan.FromMinutes(30);

    private static readonly CancellationToken Cancel = CancellationToken.None;

    private readonly ServiceProvider container = database.Infrastructure();

    public static TheoryData<string, LearningExtractionState, int?, int, int> Arms
        => new()
        {
            { "not detected", LearningExtractionState.Done, null, Rules, 0 },
            { "read partway and not detected", LearningExtractionState.Partial, null, Rules, 0 },
            { "detected with the version in use at the instant of the match", LearningExtractionState.Done, InUse, Rules, 0 },
            { "read partway and detected with the version in use since the match", LearningExtractionState.Partial, InUse, Rules, 1 },
            { "detected with the version in use before the match", LearningExtractionState.Done, InUse, Rules, -1 },
            { "detected with an earlier version since the match", LearningExtractionState.Done, Earlier, Rules, 1 },
            { "detected by earlier rules since the match", LearningExtractionState.Done, InUse, Rules - 1, 1 },
            { "detected with a later version by later rules since the match", LearningExtractionState.Done, Later, Rules + 1, 1 },
            { "still being read and not detected", LearningExtractionState.Reading, null, Rules, 0 },
        };

    public async Task InitializeAsync()
    {
        await using AsyncServiceScope scope = container.CreateAsyncScope();
        await Context(scope).Set<RecordingDetection>().ExecuteDeleteAsync(Cancel);
        await Context(scope).Set<RecordingHearing>().ExecuteDeleteAsync(Cancel);
        await Context(scope).Set<RecordingSighting>().ExecuteDeleteAsync(Cancel);
        await Context(scope).Set<LearningExtraction>().ExecuteDeleteAsync(Cancel);
        await Context(scope).Set<Recording>().ExecuteDeleteAsync(Cancel);
        await Context(scope).Set<SegmentModelVersion>().Where(version => version.Number > Earlier).ExecuteDeleteAsync(Cancel);

        foreach (int number in new[] { InUse, Later })
        {
            Assert.Equal(number, (await Versions(scope).AddAsync(null, Started, Cancel)).Number);
        }
    }

    public async Task DisposeAsync() => await container.DisposeAsync();

    [Theory(DisplayName = "BR-CS-002: the store gives a recording to be detected next exactly when its record says, beside the detection kept of it and the version in use, that it waits")]
    [MemberData(nameof(Arms))]
    public async Task TheStoreGivesARecordingWhenItWaits(string arm, LearningExtractionState state, int? modelVersion, int rulesVersion, int secondsSinceTheMatch)
    {
        Recording recording = Recorded();
        LearningExtraction record = Record(recording, state);
        RecordingDetection? kept = Kept(recording.Id, modelVersion, rulesVersion, secondsSinceTheMatch);
        await using AsyncServiceScope scope = container.CreateAsyncScope();
        await Recordings(scope).AddAsync(recording, Cancel);
        await Extractions(scope).AddAsync(record, Cancel);

        if (kept is not null)
        {
            await Detections(scope).KeepAsync(kept, Cancel);
        }

        LearningExtraction? next = await Worklist(scope).NextAsync(InUse, [], Cancel);

        Assert.True(RecordingDetection.IsAwaited(record, kept, InUse) == recording.Id.Equals(next?.RecordingId), arm);
    }

    [Fact(DisplayName = "BR-CS-002: the arms reach both answers, so that agreeing is not agreeing on one")]
    public void TheArmsReachBothAnswers()
    {
        Recording recording = Recorded();
        bool[] answers =
        [
            .. Arms.Select(arm => RecordingDetection.IsAwaited(
                Record(recording, (LearningExtractionState)arm[1]),
                Kept(recording.Id, (int?)arm[2], (int)arm[3], (int)arm[4]),
                InUse)),
        ];

        Assert.Equal([true, true, false, false, true, true, true, false, false], answers);
    }

    [Theory(DisplayName = "BR-CS-002: a recording never detected waits once it is matched with the catalog no earlier than its record last changed, and does not wait before that or with nothing read")]
    [InlineData(null, 30, false)]
    [InlineData(-1, 30, false)]
    [InlineData(0, 30, true)]
    [InlineData(1, 30, true)]
    [InlineData(1, 0, false)]
    public async Task ARecordingWaitsOnceItIsMatchedSinceItsRecordChanged(int? minutesMatchedAfterTheChange, int minutesRead, bool waits)
    {
        Recording recording = Recorded();
        DateTime? matched = minutesMatchedAfterTheChange is { } minutes ? (Started + HalfAnHour).AddMinutes(minutes) : null;
        LearningExtraction record = Record(recording, LearningExtractionState.Done, matched, TimeSpan.FromMinutes(minutesRead));
        await using AsyncServiceScope scope = container.CreateAsyncScope();
        await Recordings(scope).AddAsync(recording, Cancel);
        await Extractions(scope).AddAsync(record, Cancel);

        LearningExtraction? next = await Worklist(scope).NextAsync(InUse, [], Cancel);

        Assert.Equal((waits, waits), (RecordingDetection.IsAwaited(record, null, InUse), recording.Id.Equals(next?.RecordingId)));
    }

    [Theory(DisplayName = "BR-CD-032: the store gives a recording to be detected again exactly when words were heard in it after its detection")]
    [InlineData(null, false)]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(3, true)]
    public async Task TheStoreGivesARecordingWordsWereHeardIn(int? minutesSinceTheMatch, bool waits)
    {
        Recording recording = Recorded();
        LearningExtraction record = Record(recording, LearningExtractionState.Done);
        RecordingDetection kept = Kept(recording.Id, InUse, Rules, 120)!;
        DateTime heardAt = Matched.AddMinutes(minutesSinceTheMatch ?? 9);
        HeardWords words = HeardWords.Of(
            recording.Id,
            new PlaceToHear(TimeSpan.FromSeconds(600), TimeSpan.FromSeconds(615), PlaceToHearReason.InAdverts),
            "a-model",
            minutesSinceTheMatch is null ? string.Empty : "声",
            heardAt);
        RecordingHearing hearing = RecordingHearing.Finished(recording.Id, Matched, "a-model", [words], 0, heardAt);
        await using AsyncServiceScope scope = container.CreateAsyncScope();
        await Recordings(scope).AddAsync(recording, Cancel);
        await Extractions(scope).AddAsync(record, Cancel);
        await Detections(scope).KeepAsync(kept, Cancel);
        await scope.ServiceProvider.GetRequiredService<IHeardWordsRepository>().FinishAsync(hearing, Cancel);

        LearningExtraction? next = await Worklist(scope).NextAsync(InUse, [], Cancel);

        Assert.Equal((waits, waits), (RecordingDetection.IsAwaited(record, kept, InUse, hearing), recording.Id.Equals(next?.RecordingId)));
    }

    [Theory(DisplayName = "BR-CD-037: the store gives a recording to be detected again exactly when the letters of its sponsors were seen after its detection")]
    [InlineData(null, false)]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(3, true)]
    public async Task TheStoreGivesARecordingItsSponsorsWereSeenIn(int? minutesSinceTheMatch, bool waits)
    {
        Recording recording = Recorded();
        LearningExtraction record = Record(recording, LearningExtractionState.Done);
        RecordingDetection kept = Kept(recording.Id, InUse, Rules, 120)!;
        DateTime at = Matched.AddMinutes(minutesSinceTheMatch ?? 9);
        SponsorSighting seen = SponsorSighting.Of(recording.Id, new PlaceToSee(TimeSpan.FromSeconds(600), TimeSpan.FromSeconds(615)), SponsorLetters.Version, minutesSinceTheMatch is not null, at);
        RecordingSighting sighting = RecordingSighting.Finished(recording.Id, Matched, [seen], 0, at);
        await using AsyncServiceScope scope = container.CreateAsyncScope();
        await Recordings(scope).AddAsync(recording, Cancel);
        await Extractions(scope).AddAsync(record, Cancel);
        await Detections(scope).KeepAsync(kept, Cancel);
        await scope.ServiceProvider.GetRequiredService<ISponsorSightingRepository>().FinishAsync(sighting, Cancel);

        LearningExtraction? next = await Worklist(scope).NextAsync(InUse, [], Cancel);

        Assert.Equal((waits, waits), (RecordingDetection.IsAwaited(record, kept, InUse, null, sighting), recording.Id.Equals(next?.RecordingId)));
    }

    [Theory(DisplayName = "BR-CD-038: the store gives a recording to be detected again exactly when its caption lines were kept after its detection")]
    [InlineData(null, false)]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(3, true)]
    public async Task TheStoreGivesARecordingItsCaptionLinesWereKeptFor(int? minutesSinceTheMatch, bool waits)
    {
        Recording recording = Recorded();
        LearningExtraction record = Record(recording, LearningExtractionState.Done);
        RecordingDetection kept = Kept(recording.Id, InUse, Rules, 120)!;
        LearningDataPart part = minutesSinceTheMatch is null ? LearningDataPart.OfCaptions(0, [CaptionPresence.Hidden]) : LearningDataPart.OfCaptionLines(0, []);
        await using AsyncServiceScope scope = container.CreateAsyncScope();
        await Recordings(scope).AddAsync(recording, Cancel);
        await Extractions(scope).AddAsync(record, Cancel);
        await Detections(scope).KeepAsync(kept, Cancel);
        await Data(scope).KeepAsync(LearningDataBlock.Of(recording.Id, part, ExtractionVersion.Current, Matched.AddMinutes(minutesSinceTheMatch ?? 9)), Cancel);

        LearningExtraction? next = await Worklist(scope).NextAsync(InUse, [], Cancel);
        DateTime? keptAt = (await Data(scope).FindAsync(recording.Id, LearningDataKind.CaptionLines, 0, Cancel))?.WrittenAt;

        Assert.Equal((waits, waits), (RecordingDetection.IsAwaited(record, kept, InUse, captionLinesAt: keptAt), recording.Id.Equals(next?.RecordingId)));
    }

    [Fact(DisplayName = "BR-CD-002, BR-CD-029: a recording thrown away is read for learning, in the order the recordings began, and is not detected again")]
    public async Task ARecordingThrownAwayIsReadForLearningOnly()
    {
        LearningExtraction kept = Record(Recorded(Started.AddDays(1)), LearningExtractionState.Done);
        LearningExtraction gone = Record(Recorded(Started), LearningExtractionState.Partial);
        LearningExtraction reading = Record(Recorded(Started), LearningExtractionState.Reading);
        await using AsyncServiceScope scope = container.CreateAsyncScope();

        foreach (LearningExtraction record in new[] { kept, gone, reading })
        {
            await Extractions(scope).AddAsync(record, Cancel);
        }

        IReadOnlyList<LearningExtraction> read = await Worklist(scope).RecordsAsync([kept.RecordingId, gone.RecordingId, reading.RecordingId], Cancel);

        Assert.Equal([gone.RecordingId, kept.RecordingId], read.Select(record => record.RecordingId));
        Assert.Null(await Worklist(scope).NextAsync(InUse, [], Cancel));
    }

    private static LearningExtraction Record(Recording recording, LearningExtractionState state)
        => Record(recording, state, Matched, HalfAnHour);

    private static LearningExtraction Record(Recording recording, LearningExtractionState state, DateTime? matched, TimeSpan read)
        => LearningExtraction.Rehydrate(
            recording.Id,
            state,
            ExtractionVersion.Current,
            read,
            [],
            null,
            null,
            0,
            ProgrammeCopy.Of(recording, null),
            Started,
            Started + HalfAnHour,
            matched);

    private static RecordingDetection? Kept(RecordingId recording, int? modelVersion, int rulesVersion, int secondsSinceTheMatch)
        => modelVersion is { } version
            ? RecordingDetection.Rehydrate(
                recording,
                version,
                SegmentDetectionState.NothingFound,
                [new SegmentSpan(TimeSpan.Zero, HalfAnHour, SegmentKind.Programme, 1)],
                0,
                [],
                ExtractionVersion.Current.Number,
                Matched,
                Matched.AddSeconds(secondsSinceTheMatch),
                rulesVersion)
            : null;

    private static Recording Recorded() => Recorded(Started);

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

    private static ILearningDataRepository Data(AsyncServiceScope scope) => scope.ServiceProvider.GetRequiredService<ILearningDataRepository>();

    private static IRecordingDetectionRepository Detections(AsyncServiceScope scope)
        => scope.ServiceProvider.GetRequiredService<IRecordingDetectionRepository>();

    private static ILearningExtractionRepository Extractions(AsyncServiceScope scope)
        => scope.ServiceProvider.GetRequiredService<ILearningExtractionRepository>();

    private static IRecordingRepository Recordings(AsyncServiceScope scope)
        => scope.ServiceProvider.GetRequiredService<IRecordingRepository>();

    private static ISegmentModelVersionRepository Versions(AsyncServiceScope scope)
        => scope.ServiceProvider.GetRequiredService<ISegmentModelVersionRepository>();

    private static IDetectionWorklist Worklist(AsyncServiceScope scope)
        => scope.ServiceProvider.GetRequiredService<IDetectionWorklist>();
}
