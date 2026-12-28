using Carina.Domain.Recordings;
using Carina.Domain.Segments;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class RecordingHearingTests
{
    private const string Model = "a-model";

    private static readonly DateTime Noon = new(2026, 10, 22, 12, 0, 0, DateTimeKind.Utc);

    private static readonly RecordingId Recording = RecordingId.New();

    private static readonly PlaceToHear Place = new(TimeSpan.FromSeconds(600), TimeSpan.FromSeconds(615), PlaceToHearReason.InAdverts);

    [Fact(DisplayName = "BR-CD-032: what was heard is kept with its recording, its place and the model it was heard with")]
    public void WhatWasHeardIsKeptWithItsPlace()
    {
        HeardWords words = HeardWords.Of(Recording, Place, Model, " このあとは\0 ", Noon);

        Assert.Equal((Recording, Place.Starts, Place.Ends, Model, "このあとは", Noon), (words.RecordingId, words.Starts, words.Ends, words.Model, words.Text, words.HeardAt));
        Assert.True(words.Place.Is(Place));
        Assert.Throws<ArgumentException>(() => HeardWords.Of(Recording, Place, " ", "声", Noon));
        Assert.Throws<ArgumentException>(() => HeardWords.Of(Recording, Place, new string('m', HeardWords.ModelMaxLength + 1), "声", Noon));
        Assert.Throws<ArgumentException>(() => HeardWords.Of(Recording, Place, Model, "声", DateTime.SpecifyKind(Noon, DateTimeKind.Local)));
    }

    [Fact(DisplayName = "BR-CD-032: a recording heard to its end belongs to the rules in use, and tells when words were last heard in it")]
    public void AHearingTellsWhenWordsWereHeard()
    {
        HeardWords[] silent = [Heard(string.Empty, Noon)];
        HeardWords[] heard = [Heard("声", Noon.AddMinutes(-9)), Heard("声", Noon.AddMinutes(-5)), Heard(string.Empty, Noon.AddMinutes(-1))];

        Assert.Null(Finished([], false).WordsAt);
        Assert.Null(Finished(silent, false).WordsAt);
        Assert.Equal(Noon.AddMinutes(-5), Finished(heard, false).WordsAt);
        Assert.Equal(Noon, Finished(heard, true).WordsAt);
        Assert.Equal((Recording, SegmentRules.Version, Model, Noon), (Finished([], false).RecordingId, Finished([], false).RulesVersion, Finished([], false).Model, Finished([], false).FinishedAt));
    }

    [Fact(DisplayName = "BR-CD-032: a hearing tells which detection it followed and how many places could not be heard")]
    public void AHearingTellsWhichDetectionItFollowed()
    {
        RecordingHearing hearing = RecordingHearing.Finished(Recording, Noon, Model, [], false, 2, Noon.AddMinutes(1));

        Assert.Equal((Noon, 2), (hearing.DetectedAt, hearing.FailedPlaces));
        Assert.Throws<ArgumentOutOfRangeException>(() => RecordingHearing.Finished(Recording, Noon, Model, [], false, -1, Noon));
    }

    [Theory(DisplayName = "BR-CD-032: a recording waits to be heard until a hearing followed its detection, and once more after the app starts again when a place could not be heard")]
    [InlineData(0, 0, Model, false, false)]
    [InlineData(0, 0, "another-model", false, true)]
    [InlineData(1, 0, Model, false, true)]
    [InlineData(-1, 0, Model, false, true)]
    [InlineData(0, 1, Model, false, true)]
    [InlineData(0, 1, Model, true, false)]
    [InlineData(1, 1, Model, true, true)]
    public void ARecordingWaitsUntilAHearingFollowedItsDetection(int minutesBetween, int failed, string model, bool tried, bool waits)
        => Assert.Equal(waits, RecordingHearing.IsAwaited(Detected(Noon.AddMinutes(minutesBetween)), RecordingHearing.Finished(Recording, Noon, Model, [], false, failed, Noon.AddMinutes(5)), model, tried));

    [Fact(DisplayName = "BR-CD-032: a recording detected by the rules in use waits when it was never heard, and one not detected or detected by earlier rules does not")]
    public void OnlyADetectedRecordingWaits()
    {
        Assert.True(RecordingHearing.IsAwaited(Detected(Noon), null, Model, false));
        Assert.False(RecordingHearing.IsAwaited(null, null, Model, false));
        Assert.False(RecordingHearing.IsAwaited(Detected(Noon, SegmentRules.Version - 1), null, Model, false));
    }

    private static HeardWords Heard(string text, DateTime at) => HeardWords.Of(Recording, Place, Model, text, at);

    private static RecordingHearing Finished(HeardWords[] heard, bool now) => RecordingHearing.Finished(Recording, Noon.AddHours(-1), Model, heard, now, 0, Noon);

    private static RecordingDetection Detected(DateTime at, int rulesVersion = SegmentRules.Version)
        => RecordingDetection.Rehydrate(Recording, 1, SegmentDetectionState.NothingFound, [new SegmentSpan(TimeSpan.Zero, TimeSpan.FromMinutes(30), SegmentKind.Programme, 1)], 0, [], 1, at, at, rulesVersion);
}
