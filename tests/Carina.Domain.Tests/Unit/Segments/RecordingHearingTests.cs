using Carina.Domain.Recordings;
using Carina.Domain.Segments;
using Carina.TestSupport;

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

    [Fact(DisplayName = "BR-CD-032: a recording heard to its end belongs to the rules in use, and tells when words were last heard in it, which is its own end when the detection does not know them")]
    public void AHearingTellsWhenWordsWereHeard()
    {
        HeardWords[] silent = [Heard(string.Empty, Noon)];
        HeardWords[] heard = [Heard("声", Noon.AddMinutes(-69)), Heard("声", Noon.AddMinutes(-65)), Heard(string.Empty, Noon.AddMinutes(-61))];

        RecordingHearing earlier = Finished([]);

        Assert.Null(Finished([], earlier).WordsAt);
        Assert.Null(Finished(silent, earlier).WordsAt);
        Assert.Equal(Noon.AddMinutes(-65), Finished(heard, earlier).WordsAt);
        Assert.Equal(Noon, Finished([.. heard, Heard("声", Noon.AddMinutes(-59))], earlier).WordsAt);
        Assert.Equal((Recording, SegmentRules.Version, Model, Noon), (Finished([]).RecordingId, Finished([]).RulesVersion, Finished([]).Model, Finished([]).FinishedAt));
    }

    [Fact(DisplayName = "BR-CD-032: a model that no longer hears the words another heard at a place asks for another detection, and one that agrees that there are none does not")]
    public void AModelThatDisagreesAsksForAnother()
    {
        HeardWords silent = Heard(string.Empty, Noon.AddMinutes(-5));

        Assert.Equal(Noon, Finished([Heard("声", Noon.AddDays(-1), "another-model"), silent]).WordsAt);
        Assert.Null(Finished([Heard(string.Empty, Noon.AddDays(-1), "another-model"), silent]).WordsAt);
        Assert.Null(Finished([Heard("声", Noon.AddMinutes(-5), "another-model")]).WordsAt);
        Assert.Null(Finished([HeardWords.Of(Recording, Place with { Ends = Place.Ends + TimeSpan.FromSeconds(1) }, "another-model", "声", Noon.AddDays(-1)), silent]).WordsAt);
        Assert.Equal(Noon.AddHours(-2), Finished([Heard("声", Noon.AddDays(-1), "another-model"), Heard(string.Empty, Noon.AddHours(-2))]).WordsAt);
    }

    [Fact(DisplayName = "BR-CD-032: the first hearing of a recording asks for another detection when it holds words, whenever they were heard, because no detection has read them")]
    public void TheFirstHearingAsksForAnotherWhenItHoldsWords()
    {
        Assert.Equal(Noon, Finished([Heard("声", Noon.AddDays(-1))]).WordsAt);
        Assert.Null(Finished([Heard(string.Empty, Noon.AddDays(-1))]).WordsAt);
        Assert.Null(Finished([Heard("声", Noon.AddDays(-1), "another-model")]).WordsAt);
    }

    [Theory(DisplayName = "BR-CD-032: a recording finished with another model than before asks for another detection when either of the two holds words, and not when both are silent")]
    [InlineData("声", "", true)]
    [InlineData("", "声", true)]
    [InlineData("声", "声", true)]
    [InlineData("", "", false)]
    public void FinishingWithAnotherModelAsksForAnother(string before, string now, bool asks)
    {
        HeardWords[] first = [Heard(before, Noon.AddDays(-2), "another-model")];
        RecordingHearing earlier = Finished(first, model: "another-model", detectedAt: Noon.AddDays(-1), at: Noon.AddDays(-1).AddMinutes(-1));

        Assert.Equal(asks ? Noon : null, Finished([.. first, Heard(now, Noon.AddDays(-3))], earlier).WordsAt);
    }

    [Fact(DisplayName = "BR-CD-032: another detection asked for and not made yet is asked for again, whatever is heard now, and once made nothing asks for more")]
    public void AnotherDetectionNotMadeYetIsAskedForAgain()
    {
        HeardWords[] first = [Heard("声", Noon.AddDays(-2))];
        RecordingHearing asked = Finished(first, at: Noon.AddMinutes(-10));

        Assert.Equal(Noon.AddMinutes(-10), asked.WordsAt);
        Assert.Equal(Noon, Finished([], asked).WordsAt);
        Assert.Equal(Noon.AddDays(-2), Finished(first, asked, detectedAt: Noon.AddMinutes(-9)).WordsAt);
        Assert.Null(Finished([], asked, detectedAt: Noon.AddMinutes(-10)).WordsAt);
    }

    [Fact(DisplayName = "BR-CD-032: a hearing tells which detection it followed and how many places could not be heard")]
    public void AHearingTellsWhichDetectionItFollowed()
    {
        RecordingHearing hearing = RecordingHearing.Finished(Recording, Noon, Model, [], 2, Noon.AddMinutes(1));

        Assert.Equal((Noon, 2), (hearing.DetectedAt, hearing.FailedPlaces));
        Assert.Throws<ArgumentOutOfRangeException>(() => RecordingHearing.Finished(Recording, Noon, Model, [], -1, Noon));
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
        => Assert.Equal(waits, RecordingHearing.IsAwaited(Detected(Noon.AddMinutes(minutesBetween)), RecordingHearing.Finished(Recording, Noon, Model, [], failed, Noon.AddMinutes(5)), MadeUpSpeechModels.InUse(model), tried));

    [Theory(DisplayName = "BR-CD-032, BR-CD-039: while the model chosen has not come, a recording finished with any model does not wait for the one in its place, and one never heard does")]
    [InlineData(0, 0, Model)]
    [InlineData(0, 0, "another-model")]
    [InlineData(1, 0, Model)]
    [InlineData(0, 1, Model)]
    public void OnlyARecordingNeverHeardWaitsForTheModelInItsPlace(int minutesBetween, int failed, string model)
    {
        RecordingDetection detected = Detected(Noon.AddMinutes(minutesBetween));

        Assert.False(RecordingHearing.IsAwaited(detected, RecordingHearing.Finished(Recording, Noon, Model, [], failed, Noon.AddMinutes(5)), MadeUpSpeechModels.InUse(model, isChosen: false), false));
        Assert.True(RecordingHearing.IsAwaited(detected, null, MadeUpSpeechModels.InUse(model, isChosen: false), false));
    }

    [Fact(DisplayName = "BR-CD-032: a recording detected by the rules in use waits when it was never heard, and one not detected or detected by earlier rules does not")]
    public void OnlyADetectedRecordingWaits()
    {
        Assert.True(RecordingHearing.IsAwaited(Detected(Noon), null, MadeUpSpeechModels.InUse(Model), false));
        Assert.False(RecordingHearing.IsAwaited(null, null, MadeUpSpeechModels.InUse(Model), false));
        Assert.False(RecordingHearing.IsAwaited(Detected(Noon, SegmentRules.Version - 1), null, MadeUpSpeechModels.InUse(Model), false));
    }

    private static HeardWords Heard(string text, DateTime at, string model = Model) => HeardWords.Of(Recording, Place, model, text, at);

    private static RecordingHearing Finished(HeardWords[] heard, RecordingHearing? earlier = null, string model = Model, DateTime? detectedAt = null, DateTime? at = null)
        => RecordingHearing.Finished(Recording, detectedAt ?? Noon.AddHours(-1), model, heard, 0, at ?? Noon, earlier);

    private static RecordingDetection Detected(DateTime at, int rulesVersion = SegmentRules.Version)
        => RecordingDetection.Rehydrate(Recording, 1, SegmentDetectionState.NothingFound, [new SegmentSpan(TimeSpan.Zero, TimeSpan.FromMinutes(30), SegmentKind.Programme, 1)], 0, [], 1, at, at, rulesVersion);
}
