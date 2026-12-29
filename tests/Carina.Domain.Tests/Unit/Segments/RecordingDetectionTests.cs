using Carina.Domain.Base;
using Carina.Domain.Channels;
using Carina.Domain.Recordings;
using Carina.Domain.Segments;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class RecordingDetectionTests
{
    private static readonly DateTime Noon = new(2026, 10, 18, 12, 0, 0, DateTimeKind.Utc);

    private static readonly TimeSpan HalfAnHour = TimeSpan.FromMinutes(30);

    [Fact(DisplayName = "BR-CS-002: a detection is kept with how it ended, its stretches, the share breaks take and the candidates' seconds")]
    public void ADetectionIsKeptAsItWasJudged()
    {
        RecordingId recording = RecordingId.New();
        SegmentDetection judged = SegmentDetection.Judged(Tiled(300, 60, 1440), HalfAnHour, [TimeSpan.FromSeconds(300), TimeSpan.FromSeconds(360.004)]);

        RecordingDetection kept = RecordingDetection.Of(recording, 1, judged, 2, Noon.AddMinutes(-1), Noon);

        Assert.Equal(recording, kept.RecordingId);
        Assert.Equal(1, kept.ModelVersion);
        Assert.Equal(SegmentDetectionState.Marked, kept.State);
        Assert.Equal(judged.Segments, kept.Segments);
        Assert.Equal(60d / 1800, kept.CmShare, 12);
        Assert.Equal([TimeSpan.FromSeconds(300), TimeSpan.FromSeconds(360)], kept.Snaps);
        Assert.Equal(2, kept.ExtractionVersionNumber);
        Assert.Equal((Noon.AddMinutes(-1), Noon), (kept.CatalogUntil, kept.DetectedAt));
        Assert.Equal((SegmentRules.Version, null), (kept.RulesVersion, kept.ProgrammeFrom));
    }

    [Fact(DisplayName = "BR-CD-016: a detection is kept with where the programme started in its recording")]
    public void WhereTheProgrammeStartedIsKept()
    {
        SegmentDetection judged = SegmentDetection.Judged(Tiled(300, 60, 1440), HalfAnHour, [], TimeSpan.FromSeconds(12.5));

        Assert.Equal(TimeSpan.FromSeconds(12.5), RecordingDetection.Of(RecordingId.New(), 1, judged, 2, Noon, Noon).ProgrammeFrom);
    }

    [Fact(DisplayName = "BR-CS-002: a sequence thrown away is kept as it was, with the share breaks took")]
    public void ASequenceThrownAwayIsKept()
    {
        SegmentDetection judged = SegmentDetection.Judged(Tiled(600, 1200), HalfAnHour, []);

        RecordingDetection kept = RecordingDetection.Of(RecordingId.New(), 1, judged, 2, Noon, Noon);

        Assert.Equal(SegmentDetectionState.Discarded, kept.State);
        Assert.Equal(2, kept.Segments.Count);
        Assert.Equal(1200d / 1800, kept.CmShare, 12);
    }

    [Fact(DisplayName = "a detection read back covers its recording from zero end to end, and one that marked breaks holds two stretches or more")]
    public void ADetectionReadBackIsWhole()
    {
        Assert.Throws<ArgumentException>(() => Rehydrated(SegmentDetectionState.NothingFound, [Span(1, 1800, SegmentKind.Programme)]));
        Assert.Throws<ArgumentException>(
            () => Rehydrated(SegmentDetectionState.Marked, [Span(0, 300, SegmentKind.Programme), Span(301, 1800, SegmentKind.Break)]));
        Assert.Throws<ArgumentException>(() => Rehydrated(SegmentDetectionState.Marked, [Span(0, 1800, SegmentKind.Break)]));
        Assert.Throws<ArgumentException>(() => Rehydrated(SegmentDetectionState.NothingFound, []));
        Assert.Throws<ArgumentException>(
            () => Rehydrated(SegmentDetectionState.NothingFound, [Span(0, 1800, SegmentKind.Programme)], [TimeSpan.FromSeconds(9), TimeSpan.FromSeconds(3)]));
        Assert.Throws<ArgumentOutOfRangeException>(() => Rehydrated(SegmentDetectionState.NothingFound, [Span(0, 1800, SegmentKind.Programme)], cmShare: 1.01));
        Assert.Throws<ArgumentOutOfRangeException>(() => Rehydrated((SegmentDetectionState)7, [Span(0, 1800, SegmentKind.Programme)]));
        Assert.Throws<ArgumentException>(() => Rehydrated(SegmentDetectionState.NothingFound, [Span(0, 1800, SegmentKind.Programme)], at: DateTime.SpecifyKind(Noon, DateTimeKind.Local)));
        Assert.Throws<ArgumentOutOfRangeException>(() => Rehydrated(SegmentDetectionState.NothingFound, [Span(0, 1800, SegmentKind.Programme)], rulesVersion: -1));
        Assert.Throws<ArgumentException>(() => Rehydrated(SegmentDetectionState.NothingFound, [Span(0, 1800, SegmentKind.Programme)], programmeFrom: TimeSpan.Zero));
        Assert.Throws<ArgumentException>(() => Rehydrated(SegmentDetectionState.NothingFound, [Span(0, 1800, SegmentKind.Programme)], programmeFrom: HalfAnHour));
    }

    [Theory(DisplayName = "a recording waits to be detected once its data was read and matched, and only while no detection was made since")]
    [InlineData(LearningExtractionState.Done, true)]
    [InlineData(LearningExtractionState.Partial, true)]
    [InlineData(LearningExtractionState.Following, false)]
    [InlineData(LearningExtractionState.Waiting, false)]
    [InlineData(LearningExtractionState.Reading, false)]
    [InlineData(LearningExtractionState.Failed, false)]
    public void ARecordingWaitsToBeDetectedOnceReadAndMatched(LearningExtractionState state, bool awaited)
    {
        LearningExtraction record = Record(state, matchedAt: state is LearningExtractionState.Done or LearningExtractionState.Partial ? Noon : null);

        Assert.Equal(awaited, RecordingDetection.IsAwaited(record, null, 1));
    }

    [Fact(DisplayName = "a recording whose data still waits to be matched does not wait to be detected")]
    public void ARecordingAwaitingMatchingIsNotDetectedYet()
    {
        Assert.False(RecordingDetection.IsAwaited(Record(LearningExtractionState.Done, matchedAt: null), null, 1));
        Assert.False(RecordingDetection.IsAwaited(Record(LearningExtractionState.Done, matchedAt: Noon.AddMinutes(-20), updatedAt: Noon.AddMinutes(-10)), null, 1));
    }

    [Fact(DisplayName = "a recording detected since it was matched waits no longer, and waits again once it is matched again")]
    public void ADetectionMadeSinceTheMatchIsEnough()
    {
        LearningExtraction record = Record(LearningExtractionState.Done, matchedAt: Noon);

        Assert.False(RecordingDetection.IsAwaited(record, Detected(record.RecordingId, Noon), 1));
        Assert.False(RecordingDetection.IsAwaited(record, Detected(record.RecordingId, Noon.AddMinutes(1)), 1));
        Assert.True(RecordingDetection.IsAwaited(record, Detected(record.RecordingId, Noon.AddMinutes(-1)), 1));
        Assert.Throws<ArgumentException>(() => RecordingDetection.IsAwaited(record, Detected(RecordingId.New(), Noon), 1));
    }

    [Fact(DisplayName = "BR-CD-032: a recording waits to be detected again once words were heard in it after its detection, and not when none were heard")]
    public void WordsHeardSinceTheDetectionMakeItAgain()
    {
        LearningExtraction record = Record(LearningExtractionState.Done, matchedAt: Noon);
        RecordingDetection kept = Detected(record.RecordingId, Noon.AddMinutes(1));

        Assert.True(RecordingDetection.IsAwaited(record, kept, 1, Heard(record.RecordingId, true, Noon.AddMinutes(2))));
        Assert.False(RecordingDetection.IsAwaited(record, kept, 1, Heard(record.RecordingId, false, Noon.AddMinutes(2))));
        Assert.False(RecordingDetection.IsAwaited(record, kept, 1, Heard(record.RecordingId, true, Noon.AddMinutes(1))));
        Assert.Throws<ArgumentException>(() => RecordingDetection.IsAwaited(record, kept, 1, Heard(RecordingId.New(), true, Noon)));
    }

    [Fact(DisplayName = "BR-CD-037: a recording waits to be detected again once the letters of its sponsors were seen after its detection, and not when none were seen")]
    public void SponsorLettersSeenSinceTheDetectionMakeItAgain()
    {
        LearningExtraction record = Record(LearningExtractionState.Done, matchedAt: Noon);
        RecordingDetection kept = Detected(record.RecordingId, Noon.AddMinutes(1));

        Assert.True(RecordingDetection.IsAwaited(record, kept, 1, null, Seen(record.RecordingId, true, Noon.AddMinutes(2))));
        Assert.False(RecordingDetection.IsAwaited(record, kept, 1, null, Seen(record.RecordingId, false, Noon.AddMinutes(2))));
        Assert.False(RecordingDetection.IsAwaited(record, kept, 1, null, Seen(record.RecordingId, true, Noon.AddMinutes(1))));
        Assert.Throws<ArgumentException>(() => RecordingDetection.IsAwaited(record, kept, 1, null, Seen(RecordingId.New(), true, Noon)));
    }

    [Fact(DisplayName = "BR-CD-038: a recording waits to be detected again once its caption lines were kept after its detection, and no more once it was")]
    public void CaptionLinesKeptSinceTheDetectionMakeItAgain()
    {
        LearningExtraction record = Record(LearningExtractionState.Done, matchedAt: Noon);
        RecordingDetection kept = Detected(record.RecordingId, Noon.AddMinutes(1));

        Assert.True(RecordingDetection.IsAwaited(record, kept, 1, captionLinesAt: Noon.AddMinutes(2)));
        Assert.False(RecordingDetection.IsAwaited(record, kept, 1, captionLinesAt: Noon.AddMinutes(1)));
        Assert.False(RecordingDetection.IsAwaited(record, kept, 1, captionLinesAt: Noon));
        Assert.False(RecordingDetection.IsAwaited(record, Detected(record.RecordingId, Noon.AddMinutes(3)), 1, captionLinesAt: Noon.AddMinutes(2)));
    }

    [Fact(DisplayName = "BR-CD-020: a recording detected by earlier rules waits to be detected again, and one detected by the rules in use or by later ones does not")]
    public void ADetectionByEarlierRulesIsMadeAgain()
    {
        LearningExtraction record = Record(LearningExtractionState.Done, matchedAt: Noon);

        Assert.True(RecordingDetection.IsAwaited(record, Detected(record.RecordingId, Noon, SegmentRules.Version - 1), 1));
        Assert.False(RecordingDetection.IsAwaited(record, Detected(record.RecordingId, Noon, SegmentRules.Version), 1));
        Assert.False(RecordingDetection.IsAwaited(record, Detected(record.RecordingId, Noon, SegmentRules.Version + 1), 1));
    }

    [Fact(DisplayName = "BR-CS-002, BR-CD-029: a recording detected with a version of the model before the one in use waits to be detected again, and one detected with the version in use or a later one does not")]
    public void ADetectionByAnEarlierVersionIsMadeAgain()
    {
        LearningExtraction record = Record(LearningExtractionState.Done, matchedAt: Noon);
        RecordingDetection kept = RecordingDetection.Of(record.RecordingId, 4, SegmentDetection.Judged(Tiled(1800), HalfAnHour, []), 2, Noon, Noon);

        Assert.True(RecordingDetection.IsAwaited(record, kept, 5));
        Assert.False(RecordingDetection.IsAwaited(record, kept, 4));
        Assert.False(RecordingDetection.IsAwaited(record, kept, 3));
    }

    [Fact(DisplayName = "a recording whose data reached no further than zero has nothing to detect")]
    public void NothingReadIsNothingToDetect()
    {
        Assert.False(RecordingDetection.IsAwaited(Record(LearningExtractionState.Done, matchedAt: Noon, readThrough: TimeSpan.Zero), null, 1));
    }

    private static RecordingHearing Heard(RecordingId recording, bool words, DateTime at)
        => RecordingHearing.Finished(
            recording,
            at.AddMinutes(-1),
            "a-model",
            [HeardWords.Of(recording, new PlaceToHear(TimeSpan.FromSeconds(600), TimeSpan.FromSeconds(615), PlaceToHearReason.InAdverts), "a-model", words ? "声" : string.Empty, at)],
            0,
            at);

    private static RecordingSighting Seen(RecordingId recording, bool shows, DateTime at)
        => RecordingSighting.Finished(recording, at.AddMinutes(-1), [SponsorSighting.Of(recording, new PlaceToSee(TimeSpan.FromSeconds(600), TimeSpan.FromSeconds(615)), SponsorLetters.Version, shows, at)], 0, at);

    private static RecordingDetection Detected(RecordingId recording, DateTime at)
        => RecordingDetection.Of(recording, 1, SegmentDetection.Judged(Tiled(1800), HalfAnHour, []), 2, at, at);

    private static RecordingDetection Detected(RecordingId recording, DateTime at, int rulesVersion)
        => RecordingDetection.Rehydrate(recording, 1, SegmentDetectionState.NothingFound, Tiled(1800), 0, [], 2, at, at, rulesVersion);

    private static RecordingDetection Rehydrated(
        SegmentDetectionState state,
        IReadOnlyList<SegmentSpan> segments,
        IReadOnlyList<TimeSpan>? snaps = null,
        double cmShare = 0,
        DateTime? at = null,
        int rulesVersion = SegmentRules.Version,
        TimeSpan? programmeFrom = null)
        => RecordingDetection.Rehydrate(RecordingId.New(), 1, state, segments, cmShare, snaps ?? [], 2, Noon, at ?? Noon, rulesVersion, programmeFrom);

    private static LearningExtraction Record(
        LearningExtractionState state,
        DateTime? matchedAt,
        DateTime? updatedAt = null,
        TimeSpan? readThrough = null)
        => LearningExtraction.Rehydrate(
            RecordingId.New(),
            state,
            state is LearningExtractionState.Waiting ? null : ExtractionVersion.Current,
            readThrough ?? HalfAnHour,
            [],
            null,
            state is LearningExtractionState.Failed ? new ExtractionFailureDetail(ExtractionFailure.Other, "unreadable") : null,
            state is LearningExtractionState.Failed ? 1 : 0,
            Programme(),
            Noon.AddHours(-1),
            updatedAt ?? Noon.AddMinutes(-10),
            matchedAt);

    private static ProgrammeCopy Programme()
        => new(new NetworkId(1), new ServiceId(1), Noon.AddHours(-1), Noon.AddMinutes(-30), Noon.AddHours(-1), "架空の物語", [], [], null, AudioMode.Stereo, null);

    private static SegmentSpan Span(double starts, double ends, SegmentKind kind)
        => new(TimeSpan.FromSeconds(starts), TimeSpan.FromSeconds(ends), kind, null);

    private static SegmentSpan[] Tiled(params double[] lengths)
    {
        List<SegmentSpan> spans = [];
        TimeSpan at = TimeSpan.Zero;

        for (int index = 0; index < lengths.Length; index++)
        {
            TimeSpan next = at + TimeSpan.FromSeconds(lengths[index]);
            spans.Add(new SegmentSpan(at, next, index % 2 is 0 ? SegmentKind.Programme : SegmentKind.Break, 0.9));
            at = next;
        }

        return [.. spans];
    }
}
