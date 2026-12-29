using Carina.Domain.Recordings;
using Carina.Domain.Segments;
using Carina.Infrastructure.Segments;
using Carina.TestSupport;

using Microsoft.Extensions.Logging;

using static Carina.Infrastructure.Tests.Unit.Infra.Segments.SegmentDetectionHarness;

namespace Carina.Infrastructure.Tests.Unit.Infra.Segments;

[Trait("Category", "Unit")]
public sealed class SegmentDetectionJobTests
{
    private static readonly double[] ABreak = [100, 130, 160];

    [Fact(DisplayName = "BR-CD-004: nothing is detected in spare time while something is being recorded")]
    public async Task NothingIsDetectedInSpareTimeWhileRecording()
    {
        using SegmentDetectionHarness harness = new();
        await harness.ReadAsync(0, "架空の物語");
        harness.Recording = true;

        SegmentDetectionLook look = await harness.Job().LookAsync(CancellationToken.None);

        Assert.Equal(new SegmentDetectionLook(SpareTimeVerdict.Recording, null), look);
        Assert.Empty(harness.Worklist.Read);
    }

    [Fact(DisplayName = "BR-CS-002: a recording is detected by the version in use and kept with how it ended: marked with its breaks, or nothing found")]
    public async Task ADetectionIsKeptForTheVersionInUse()
    {
        using SegmentDetectionHarness harness = new();
        RecordingId plain = await harness.ReadAsync(1, "架空のクイズ");
        RecordingId withABreak = await harness.ReadAsync(0, "架空の物語", cuts: ABreak);
        SegmentDetectionJob job = harness.Job();

        SegmentDetectionLook first = await job.LookAsync(CancellationToken.None);
        SegmentDetectionLook second = await job.LookAsync(CancellationToken.None);

        RecordingDetection marked = harness.Detections.Of(withABreak)!;
        RecordingDetection nothing = harness.Detections.Of(plain)!;
        Assert.Same(marked, first.Detected);
        Assert.Same(nothing, second.Detected);
        Assert.Equal(SegmentDetectionState.Marked, marked.State);
        Assert.Equal(
            [(0d, 100d, SegmentKind.Programme), (100d, 160d, SegmentKind.Break), (160d, 300d, SegmentKind.Programme)],
            marked.Segments.Select(segment => (Math.Round(segment.Starts.TotalSeconds, 1), Math.Round(segment.Ends.TotalSeconds, 1), segment.Kind)));
        Assert.Equal(0.2, marked.CmShare, 3);
        Assert.Equal([100d, 130d, 160d], marked.Snaps.Select(snap => Math.Round(snap.TotalSeconds, 1)));
        Assert.Equal(LearningData.ExtractionVersion, marked.ExtractionVersionNumber);
        Assert.Equal((Now, Now), (marked.CatalogUntil, marked.DetectedAt));
        Assert.Equal(SegmentDetectionState.NothingFound, nothing.State);
        Assert.Equal(0, nothing.CmShare);
        Assert.Equal((harness.Versions.InUse.Number, harness.Versions.InUse.Number), (marked.ModelVersion, nothing.ModelVersion));
    }

    [Fact(DisplayName = "a recording matched at once is detected at once, even while something is being recorded, and the rest wait for spare time")]
    public async Task ARecordingMatchedAtOnceIsDetectedAtOnce()
    {
        using SegmentDetectionHarness harness = new();
        RecordingId waiting = await harness.ReadAsync(7, "架空のクイズ");
        RecordingId matched = await harness.ReadAsync(0, "架空の物語", cuts: ABreak);
        harness.Recording = true;
        SegmentDetectionJob job = harness.Job();

        SegmentDetectionLook atOnce = await job.DetectMatchedAsync(matched, CancellationToken.None);
        SegmentDetectionLook inSpareTime = await job.LookAsync(CancellationToken.None);

        Assert.Null(atOnce.Verdict);
        Assert.Equal(matched, atOnce.Detected?.RecordingId);
        Assert.NotNull(harness.Detections.Of(matched));
        Assert.Equal(new SegmentDetectionLook(SpareTimeVerdict.Recording, null), inSpareTime);
        Assert.Null(harness.Detections.Of(waiting));
    }

    [Fact(DisplayName = "a recording whose data still waits to be matched, or already detected since it was matched, is detected on neither path")]
    public async Task OnlyARecordingMatchedAndNotYetDetectedIsDetected()
    {
        using SegmentDetectionHarness harness = new();
        RecordingId unmatched = await harness.ReadAsync(0, "架空の物語", matched: false);
        RecordingId detected = await harness.ReadAsync(1, "架空のクイズ");
        SegmentDetectionJob job = harness.Job();
        await job.DetectMatchedAsync(detected, CancellationToken.None);
        int kept = harness.Detections.Keeps;

        SegmentDetectionLook notMatched = await job.DetectMatchedAsync(unmatched, CancellationToken.None);
        SegmentDetectionLook again = await job.DetectMatchedAsync(detected, CancellationToken.None);
        SegmentDetectionLook look = await job.LookAsync(CancellationToken.None);

        Assert.Equal(new SegmentDetectionLook(null, null), notMatched);
        Assert.Equal(new SegmentDetectionLook(null, null), again);
        Assert.Equal(new SegmentDetectionLook(SpareTimeVerdict.Spare, null), look);
        Assert.Equal(kept, harness.Detections.Keeps);
    }

    [Fact(DisplayName = "one recording is detected a look, the most recently started first, a recording thrown away is not detected in spare time, and a look with none waiting detects nothing")]
    public async Task OneRecordingIsDetectedALook()
    {
        using SegmentDetectionHarness harness = new();
        RecordingId older = await harness.ReadAsync(3, "架空のクイズ");
        RecordingId thrownAway = await harness.ReadAsync(2, "架空の天気");
        RecordingId newer = await harness.ReadAsync(1, "架空の物語");
        harness.Worklist.Kept.Remove(thrownAway);
        SegmentDetectionJob job = harness.Job();

        SegmentDetectionLook first = await job.LookAsync(CancellationToken.None);
        SegmentDetectionLook second = await job.LookAsync(CancellationToken.None);
        SegmentDetectionLook third = await job.LookAsync(CancellationToken.None);

        Assert.Equal(newer, first.Detected?.RecordingId);
        Assert.Equal(older, second.Detected?.RecordingId);
        Assert.Equal(new SegmentDetectionLook(SpareTimeVerdict.Spare, null), third);
        Assert.Null(harness.Detections.Of(thrownAway));
    }

    [Fact(DisplayName = "BR-CS-002, BR-CS-003: a recording detected with the version in use does not wait, and once a version is added every recording still kept is detected again with it in spare time, the most recently started first")]
    public async Task AVersionAddedSinceDetectsEveryRecordingAgain()
    {
        using SegmentDetectionHarness harness = new();
        RecordingId older = await harness.ReadAsync(2, "架空のクイズ");
        RecordingId newer = await harness.ReadAsync(1, "架空の物語", cuts: AnOpening, anime: true);
        SegmentDetectionJob job = harness.Job();
        await job.LookAsync(CancellationToken.None);
        await job.LookAsync(CancellationToken.None);

        SegmentDetectionLook before = await job.LookAsync(CancellationToken.None);
        SegmentDetectionState byTheRules = harness.Detections.Of(newer)!.State;
        harness.Versions.Keep(2, HandMadeModels.ForBothThemes);
        SegmentDetectionLook first = await job.LookAsync(CancellationToken.None);
        SegmentDetectionLook second = await job.LookAsync(CancellationToken.None);
        SegmentDetectionLook third = await job.LookAsync(CancellationToken.None);

        Assert.Equal(new SegmentDetectionLook(SpareTimeVerdict.Spare, null), before);
        Assert.Equal((newer, 2), (first.Detected?.RecordingId, first.Detected?.ModelVersion));
        Assert.Equal((older, 2), (second.Detected?.RecordingId, second.Detected?.ModelVersion));
        Assert.Equal(new SegmentDetectionLook(SpareTimeVerdict.Spare, null), third);
        Assert.Equal((SegmentDetectionState.NothingFound, SegmentDetectionState.Marked), (byTheRules, first.Detected?.State));
        Assert.Equal(2, harness.Detections.All().Count);
    }

    [Fact(DisplayName = "BR-CS-003: a recording matched at once is detected at once also when it was detected with an earlier version, one without a model following a model included, and not when it was detected with the version in use")]
    public async Task ARecordingMatchedAtOnceIsDetectedAgainByALaterVersion()
    {
        using SegmentDetectionHarness harness = new();
        RecordingId recording = await harness.ReadAsync(0, "架空の物語", cuts: AnOpening, anime: true);
        SegmentDetectionJob job = harness.Job();
        harness.Versions.Keep(2, HandMadeModels.ForBothThemes);
        SegmentDetectionLook byTheModel = await job.DetectMatchedAsync(recording, CancellationToken.None);
        harness.Versions.Keep(3);

        SegmentDetectionLook byTheRules = await job.DetectMatchedAsync(recording, CancellationToken.None);
        SegmentDetectionLook again = await job.DetectMatchedAsync(recording, CancellationToken.None);

        Assert.Equal((2, SegmentDetectionState.Marked), (byTheModel.Detected?.ModelVersion, byTheModel.Detected?.State));
        Assert.Equal((3, SegmentDetectionState.NothingFound), (byTheRules.Detected?.ModelVersion, byTheRules.Detected?.State));
        Assert.Equal(new SegmentDetectionLook(null, null), again);
    }

    [Fact(DisplayName = "BR-CS-002: the detection made with an earlier version is kept until the one made with the version in use takes its place, while the machine is busy and when the recording cannot be detected again too")]
    public async Task TheEarlierDetectionStaysUntilTheNewOneIsKept()
    {
        using SegmentDetectionHarness harness = new();
        RecordingId recording = await harness.ReadAsync(1, "架空の物語", cuts: AnOpening, anime: true);
        await harness.Job().LookAsync(CancellationToken.None);
        RecordingDetection earlier = harness.Detections.Of(recording)!;
        harness.Versions.Keep(2, HandMadeModels.ForBothThemes);

        harness.Recording = true;
        await harness.Job().LookAsync(CancellationToken.None);
        RecordingDetection whileRecording = harness.Detections.Of(recording)!;
        harness.Recording = false;
        harness.Worklist.Unreadable.Add(recording);
        await harness.Job().LookAsync(CancellationToken.None);
        RecordingDetection whileUnreadable = harness.Detections.Of(recording)!;
        harness.Worklist.Unreadable.Clear();
        SegmentDetectionLook again = await harness.Job().LookAsync(CancellationToken.None);

        Assert.Equal(1, earlier.ModelVersion);
        Assert.Same(earlier, whileRecording);
        Assert.Same(earlier, whileUnreadable);
        Assert.Equal(2, again.Detected?.ModelVersion);
        Assert.Same(again.Detected, Assert.Single(harness.Detections.All()));
    }

    [Fact(DisplayName = "BR-CD-020: once the rules that decide the breaks are later ones, every recording still kept is detected again in spare time by the version in use, the detection taking the place of the one kept")]
    public async Task LaterRulesDetectEveryRecordingAgain()
    {
        using SegmentDetectionHarness harness = new();
        RecordingId older = await harness.ReadAsync(2, "架空のクイズ");
        RecordingId newer = await harness.ReadAsync(1, "架空の物語", cuts: ABreak);
        SegmentDetectionJob job = harness.Job();
        await ByEarlierRules(harness, older);
        await ByEarlierRules(harness, newer);

        SegmentDetectionLook first = await job.LookAsync(CancellationToken.None);
        SegmentDetectionLook second = await job.LookAsync(CancellationToken.None);
        SegmentDetectionLook third = await job.LookAsync(CancellationToken.None);

        Assert.Equal([newer, older], new[] { first, second }.Select(look => look.Detected?.RecordingId));
        Assert.Null(third.Detected);
        Assert.Equal(2, harness.Detections.All().Count);
        Assert.All(harness.Detections.All(), detection => Assert.Equal(SegmentRules.Version, detection.RulesVersion));
        Assert.Equal(SegmentDetectionState.Marked, harness.Detections.Of(newer)!.State);
    }

    [Fact(DisplayName = "BR-CD-004, BR-CD-022: a first episode has no opening while no other is recorded, and once a later one that shows the same film is matched it is detected again in spare time and the film marked as the opening")]
    public async Task AFirstEpisodeIsDetectedAgainOnceAnotherIsMatched()
    {
        using SegmentDetectionHarness harness = new();
        RecordingId recording = await harness.ReadAsync(7, "架空の物語", theme: [20, 90]);
        SegmentDetectionJob job = harness.Job();
        await job.LookAsync(CancellationToken.None);
        SegmentDetectionState before = harness.Detections.Of(recording)!.State;
        await harness.ReadAsync(0, "架空の物語", theme: [20, 90], matched: false);

        LearningExtraction record = harness.Records.Row(recording)!;
        Assert.True(record.CatalogChanged(Now.AddMinutes(1)));
        harness.Records.Hold(record);
        SegmentDetectionLook again = await job.LookAsync(CancellationToken.None);

        RecordingDetection opened = Assert.Single(harness.Detections.All());
        Assert.Equal((SegmentDetectionState.NothingFound, SegmentDetectionState.Marked), (before, opened.State));
        Assert.Same(opened, again.Detected);
        Assert.Equal(
            [(SegmentKind.Programme, null), (SegmentKind.Opening, 1d), (SegmentKind.Programme, null)],
            opened.Segments.Select(segment => (segment.Kind, segment.Probability)));
        Assert.Equal(20, opened.Segments[1].Starts.TotalSeconds, 0.6);
        Assert.Equal(90, opened.Segments[1].Ends.TotalSeconds, 0.6);
        Assert.Equal(0, opened.CmShare);
    }

    [Theory(DisplayName = "BR-CD-038: a recording whose caption lines were kept after it was detected is detected again, once, on either path, and its breaks stay as they were")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CaptionLinesKeptAfterTheDetectionMakeItAgainOnce(bool matchedAtOnce)
    {
        using SegmentDetectionHarness harness = new();
        RecordingId recording = await harness.ReadAsync(0, "架空の物語", cuts: ABreak);
        await harness.Job().LookAsync(CancellationToken.None);
        RecordingDetection before = harness.Detections.Of(recording)!;

        await harness.Data.KeepAsync(LearningDataBlock.Of(recording, LearningDataPart.OfCaptionLines(0, []), ExtractionVersion.Current, Now.AddMinutes(1)), CancellationToken.None);
        RecordingDetection? again = await DetectedAsync(2);
        RecordingDetection? once = await DetectedAsync(3);

        Assert.Equal((Now.AddMinutes(2), null), (again?.DetectedAt, once?.DetectedAt));
        Assert.Equal(before.Segments, again?.Segments);

        async Task<RecordingDetection?> DetectedAsync(int minutes)
        {
            SegmentDetectionJob job = harness.Job(at: Now.AddMinutes(minutes));

            return (matchedAtOnce ? await job.DetectMatchedAsync(recording, CancellationToken.None) : await job.LookAsync(CancellationToken.None)).Detected;
        }
    }

    [Fact(DisplayName = "BR-CD-038: a recording detected while its caption lines are being written is detected with them")]
    public async Task CaptionLinesBeingWrittenAreWaitedFor()
    {
        HandTurnedClock clock = new(new DateTimeOffset(Now, TimeSpan.Zero));
        using SegmentDetectionHarness harness = new(clock);
        RecordingId recording = await harness.ReadAsync(0, "架空の物語");
        TaskCompletionSource written = new();
        harness.Data.Kept = written.Task;

        Task writing = KeepLinesAsync(harness, recording);
        clock.Turn(TimeSpan.FromSeconds(1));
        Task<SegmentDetectionLook> detecting = harness.Job().LookAsync(CancellationToken.None);
        written.SetResult();
        await writing;

        Assert.NotNull((await detecting).Detected);
        Assert.Equal([Now], harness.Worklist.CaptionLinesRead);
        Assert.Null((await harness.Job().LookAsync(CancellationToken.None)).Detected);
    }

    [Theory(DisplayName = "BR-CD-038: a recording whose caption lines come to be written while it is being detected is detected again, on either path")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CaptionLinesWrittenDuringTheDetectionMakeItAgain(bool matchedAtOnce)
    {
        HandTurnedClock clock = new(new DateTimeOffset(Now, TimeSpan.Zero));
        using SegmentDetectionHarness harness = new(clock);
        RecordingId recording = await harness.ReadAsync(0, "架空の物語");
        Task writing = Task.CompletedTask;
        harness.Worklist.OnceRead = WrittenMeanwhile;

        RecordingDetection? first = await DetectedAsync();
        await writing;
        clock.Turn(TimeSpan.FromSeconds(1));
        RecordingDetection? again = await DetectedAsync();

        Assert.Equal([null, Now.AddSeconds(1)], harness.Worklist.CaptionLinesRead);
        Assert.Equal((Now, Now.AddSeconds(2)), (first?.DetectedAt, again?.DetectedAt));
        Assert.Null(await DetectedAsync());

        async Task<RecordingDetection?> DetectedAsync()
            => (matchedAtOnce ? await harness.Job().DetectMatchedAsync(recording, CancellationToken.None) : await harness.Job().LookAsync(CancellationToken.None)).Detected;

        void WrittenMeanwhile()
        {
            harness.Worklist.OnceRead = null;
            clock.Turn(TimeSpan.FromSeconds(1));
            writing = KeepLinesAsync(harness, recording);
        }
    }

    [Fact(DisplayName = "BR-CD-038: caption lines that wait behind two detections are kept at the time they are written, and the recording is detected again")]
    public async Task CaptionLinesWaitingBehindDetectionsMakeItAgain()
    {
        HandTurnedClock clock = new(new DateTimeOffset(Now, TimeSpan.Zero));
        using SegmentDetectionHarness harness = new(clock);
        RecordingId recording = await harness.ReadAsync(0, "架空の物語");
        List<Task> waiting = [];
        harness.Worklist.OnceRead = DetectedAndWrittenMeanwhile;

        await harness.Job().DetectMatchedAsync(recording, CancellationToken.None);
        await Task.WhenAll(waiting);

        Assert.NotNull((await harness.Job().LookAsync(CancellationToken.None)).Detected);
        Assert.Null((await harness.Job().LookAsync(CancellationToken.None)).Detected);

        void DetectedAndWrittenMeanwhile()
        {
            harness.Worklist.OnceRead = AfterTheSecond;
            waiting.Add(harness.Job().DetectMatchedAsync(recording, CancellationToken.None));
            clock.Turn(TimeSpan.FromSeconds(1));
            waiting.Add(KeepLinesAsync(harness, recording));
            clock.Turn(TimeSpan.FromSeconds(1));
        }

        void AfterTheSecond()
        {
            harness.Worklist.OnceRead = null;
            clock.Turn(TimeSpan.FromSeconds(1));
        }
    }

    [Fact(DisplayName = "a recording matched again after it was detected is detected again, the detection taking the place of the one kept")]
    public async Task ARecordingMatchedAgainIsDetectedAgain()
    {
        using SegmentDetectionHarness harness = new();
        RecordingId recording = await harness.ReadAsync(1, "架空の物語");
        SegmentDetectionJob job = harness.Job();
        await job.LookAsync(CancellationToken.None);

        harness.ReadAgain(recording);
        SegmentDetectionLook again = await job.LookAsync(CancellationToken.None);

        Assert.Equal(recording, again.Detected?.RecordingId);
        Assert.Equal(2, harness.Detections.Keeps);
        Assert.Single(harness.Detections.All());
        Assert.Equal(LearningData.ExtractionVersion + 1, harness.Detections.Of(recording)!.ExtractionVersionNumber);
    }

    [Fact(DisplayName = "BR-CD-004: a recording detected before the catalog changed under it is detected again in spare time ahead of a later one whose catalog did not change")]
    public async Task ARecordingWhoseCatalogChangedIsDetectedAgain()
    {
        using SegmentDetectionHarness harness = new();
        RecordingId changed = await harness.ReadAsync(2, "架空の物語");
        RecordingId unchanged = await harness.ReadAsync(1, "架空のクイズ");
        SegmentDetectionJob job = harness.Job();
        await job.LookAsync(CancellationToken.None);
        await job.LookAsync(CancellationToken.None);

        LearningExtraction record = harness.Records.Row(changed)!;
        Assert.True(record.CatalogChanged(Now.AddMinutes(1)));
        harness.Records.Hold(record);
        SegmentDetectionLook again = await job.LookAsync(CancellationToken.None);

        Assert.Equal(changed, again.Detected?.RecordingId);
        Assert.Equal(3, harness.Detections.Keeps);
    }

    [Fact(DisplayName = "a recording whose detection fails is passed over until the app starts again, which is an error naming it and why, and the next one is detected")]
    public async Task ARecordingWhoseDetectionFailsIsPassedOver()
    {
        using SegmentDetectionHarness harness = new();
        RecordingId older = await harness.ReadAsync(2, "架空のクイズ");
        RecordingId unreadable = await harness.ReadAsync(1, "架空の物語");
        harness.Worklist.Unreadable.Add(unreadable);
        SegmentDetectionJob job = harness.Job();

        SegmentDetectionLook failed = await job.LookAsync(CancellationToken.None);
        SegmentDetectionLook next = await job.LookAsync(CancellationToken.None);
        SegmentDetectionLook after = await job.LookAsync(CancellationToken.None);

        Assert.Equal(new SegmentDetectionLook(SpareTimeVerdict.Spare, null), failed);
        Assert.Equal([unreadable], job.PassedOver);
        Assert.Equal(older, next.Detected?.RecordingId);
        Assert.Null(after.Detected);
        Assert.Null(harness.Detections.Of(unreadable));
        (LogLevel level, string line, Exception? failure) = Assert.Single(harness.Log.Lines);
        Assert.Equal(LogLevel.Error, level);
        Assert.Contains(unreadable.Wire, line, StringComparison.Ordinal);
        Assert.IsType<InvalidDataException>(failure);
    }

    [Fact(DisplayName = "the running job detects a recording matched at once as soon as it is told, without waiting for its next look")]
    public async Task TheRunningJobDetectsARecordingAsSoonAsItIsTold()
    {
        using SegmentDetectionHarness harness = new();
        RecordingId waiting = await harness.ReadAsync(7, "架空のクイズ");
        RecordingId matched = await harness.ReadAsync(0, "架空の物語");
        harness.Recording = true;
        SegmentDetectionJob job = harness.Job(new SegmentDetectionSettings { BeforeFirstLook = TimeSpan.FromHours(1), BetweenLooks = TimeSpan.FromHours(1) });

        await job.StartAsync(CancellationToken.None);
        harness.MatchedAtOnce.Tell(matched);
        await Eventually.Happens(() => harness.Detections.Of(matched) is not null, "the recording told was never detected");
        await job.StopAsync(CancellationToken.None);

        Assert.Null(harness.Detections.Of(waiting));
    }

    [Fact(DisplayName = "the running job detects the recordings waiting for spare time on its own looks, the next soon after a detection")]
    public async Task TheRunningJobDetectsTheWaitingRecordingsOnItsOwnLooks()
    {
        using SegmentDetectionHarness harness = new();
        RecordingId older = await harness.ReadAsync(3, "架空のクイズ");
        RecordingId newer = await harness.ReadAsync(1, "架空の物語");
        SegmentDetectionJob job = harness.Job(new SegmentDetectionSettings
        {
            BeforeFirstLook = TimeSpan.FromMilliseconds(10),
            BetweenLooks = TimeSpan.FromHours(1),
            AfterADetection = TimeSpan.FromMilliseconds(10),
        });

        await job.StartAsync(CancellationToken.None);
        await Eventually.Happens(
            () => harness.Detections.Of(older) is not null && harness.Detections.Of(newer) is not null,
            "the recordings waiting for spare time were never both detected");
        await job.StopAsync(CancellationToken.None);

        Assert.Equal(newer, harness.Worklist.Read[0]);
    }

    [Fact(DisplayName = "the running job writes one log line for each recording it detects: by which version, as soon as it was matched or in spare time, and what it found")]
    public async Task TheRunningJobWritesWhatItDetected()
    {
        using SegmentDetectionHarness harness = new();
        RecordingId waiting = await harness.ReadAsync(7, "架空のクイズ");
        RecordingId matched = await harness.ReadAsync(0, "架空の物語", cuts: ABreak);
        harness.Versions.Keep(2);
        harness.MatchedAtOnce.Tell(matched);
        SegmentDetectionJob job = harness.Job(new SegmentDetectionSettings { BeforeFirstLook = TimeSpan.FromMilliseconds(10), BetweenLooks = TimeSpan.FromHours(1), AfterADetection = TimeSpan.FromHours(1) });

        await job.StartAsync(CancellationToken.None);
        await Eventually.Happens(() => harness.Detections.Of(waiting) is not null, "the recording waiting for spare time was never detected");
        await job.StopAsync(CancellationToken.None);

        Assert.Equal(
            [
                (LogLevel.Information, $"Recording {matched.Wire} was detected by version 2 as soon as it was matched: Marked, 3 stretch(es), breaks taking 20.0 %."),
                (LogLevel.Information, $"Recording {waiting.Wire} was detected by version 2 in spare time: NothingFound, 1 stretch(es), breaks taking 0.0 %."),
            ],
            harness.Log.Lines.Select(line => (line.Level, line.Line)));
    }

    [Fact(DisplayName = "the counting of a detection runs on the lowest priority scheduler: the readings and the detection itself")]
    public async Task TheCountingRunsOnTheLowestPriorityScheduler()
    {
        using SegmentDetectionHarness harness = new();
        RecordingId recording = await harness.ReadAsync(0, "架空の物語");
        long before = harness.Lowest.Ran;

        await harness.Job().DetectMatchedAsync(recording, CancellationToken.None);

        Assert.Equal(before + 2, harness.Lowest.Ran);
    }

    private static async Task ByEarlierRules(SegmentDetectionHarness harness, RecordingId recording)
        => await harness.Detections.KeepAsync(
            RecordingDetection.Rehydrate(
                recording,
                SegmentModelVersion.FirstNumber,
                SegmentDetectionState.NothingFound,
                [new SegmentSpan(TimeSpan.Zero, TimeSpan.FromSeconds(Seconds), SegmentKind.Programme, 0.9)],
                0,
                [],
                LearningData.ExtractionVersion,
                Now,
                Now,
                SegmentRules.Version - 1),
            CancellationToken.None);

    private static Task KeepLinesAsync(SegmentDetectionHarness harness, RecordingId recording)
        => harness.Store.KeepPartsAsync(recording, [LearningDataPart.OfCaptionLines(0, [])], ExtractionVersion.Current, Now, CancellationToken.None);
}
