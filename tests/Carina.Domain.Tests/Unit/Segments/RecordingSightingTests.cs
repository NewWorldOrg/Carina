using Carina.Domain.Recordings;
using Carina.Domain.Segments;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class RecordingSightingTests
{
    private static readonly DateTime Noon = new(2026, 10, 22, 12, 0, 0, DateTimeKind.Utc);

    private static readonly RecordingId Recording = RecordingId.New();

    private static readonly PlaceToSee Place = new(TimeSpan.FromSeconds(600), TimeSpan.FromSeconds(615));

    [Fact(DisplayName = "BR-CD-037: what was seen is kept with its recording, its place and the version of the reader")]
    public void WhatWasSeenIsKeptWithItsPlace()
    {
        SponsorSighting seen = SponsorSighting.Of(Recording, Place, 3, true, Noon);

        Assert.Equal((Recording, Place.Starts, Place.Ends, 3, true, Noon), (seen.RecordingId, seen.Starts, seen.Ends, seen.ReaderVersion, seen.ShowsSponsors, seen.SeenAt));
        Assert.Equal(new SeenPlace(Place.Starts, Place.Ends, true), seen.Place);
        Assert.Throws<ArgumentOutOfRangeException>(() => SponsorSighting.Of(Recording, Place, 0, true, Noon));
        Assert.Throws<ArgumentException>(() => SponsorSighting.Of(Recording, new PlaceToSee(Place.Ends, Place.Starts), 1, true, Noon));
        Assert.Throws<ArgumentException>(() => SponsorSighting.Of(Recording, Place, 1, true, DateTime.SpecifyKind(Noon, DateTimeKind.Local)));
    }

    [Fact(DisplayName = "BR-CD-037: a recording looked at to its end belongs to the rules and the reader in use, and tells which detection it followed and how many places could not be read")]
    public void ASightingTellsWhatItFollowed()
    {
        RecordingSighting sighting = Finished([], failed: 2);

        Assert.Equal((Recording, SegmentRules.Version, SponsorLetters.Version), (sighting.RecordingId, sighting.RulesVersion, sighting.ReaderVersion));
        Assert.Equal((Noon.AddHours(-1), Noon, 2), (sighting.DetectedAt, sighting.FinishedAt, sighting.FailedPlaces));
        Assert.Throws<ArgumentOutOfRangeException>(() => Finished([], failed: -1));
    }

    [Fact(DisplayName = "BR-CD-037: letters seen since the detection ask for another at the end of the look, also when they were kept before an interruption, and those the detection knew ask for none")]
    public void LettersSeenSinceTheDetectionAskForAnother()
    {
        Assert.Null(Finished([]).LettersAt);
        Assert.Null(Finished([Seen(false, -5)]).LettersAt);
        Assert.Equal(Noon, Finished([Seen(true, -59), Seen(false, -5)]).LettersAt);
        Assert.Equal(Noon.AddMinutes(-61), Finished([Seen(true, -70), Seen(true, -61), Seen(false, -5)]).LettersAt);
    }

    [Fact(DisplayName = "BR-CD-037: a later reader that no longer sees the letters asks for another detection, and one that agrees that there are none does not")]
    public void ALaterReaderThatDisagreesAsksForAnother()
    {
        Assert.Equal(Noon, Finished([Seen(true, -90, SponsorLetters.Version + 1), Seen(false, -5)]).LettersAt);
        Assert.Null(Finished([Seen(false, -90, SponsorLetters.Version + 1), Seen(false, -5)]).LettersAt);
        Assert.Null(Finished([Seen(true, -5, SponsorLetters.Version + 1)]).LettersAt);
    }

    [Theory(DisplayName = "BR-CD-037: a recording waits to be looked at until a look followed its detection, and once more after the app starts again when a place could not be read")]
    [InlineData(0, 0, 0, false, false)]
    [InlineData(0, 0, 1, false, true)]
    [InlineData(1, 0, 0, false, true)]
    [InlineData(-1, 0, 0, false, true)]
    [InlineData(0, 1, 0, false, true)]
    [InlineData(0, 1, 0, true, false)]
    [InlineData(1, 1, 0, true, true)]
    public void ARecordingWaitsUntilALookFollowedItsDetection(int minutesBetween, int failed, int laterReader, bool tried, bool waits)
        => Assert.Equal(
            waits,
            RecordingSighting.IsAwaited(Detected(Noon.AddHours(-1).AddMinutes(minutesBetween)), Finished([], failed), SponsorLetters.Version + laterReader, tried));

    [Fact(DisplayName = "BR-CD-037: a recording detected by the rules in use waits when it was never looked at, and one not detected or detected by earlier rules does not")]
    public void OnlyADetectedRecordingWaits()
    {
        Assert.True(RecordingSighting.IsAwaited(Detected(Noon), null, SponsorLetters.Version, false));
        Assert.False(RecordingSighting.IsAwaited(null, null, SponsorLetters.Version, false));
        Assert.False(RecordingSighting.IsAwaited(Detected(Noon, SegmentRules.Version - 1), null, SponsorLetters.Version, false));
    }

    private static SponsorSighting Seen(bool shows, int minutes, int version = SponsorLetters.Version) => SponsorSighting.Of(Recording, Place, version, shows, Noon.AddMinutes(minutes));

    private static RecordingSighting Finished(SponsorSighting[] seen, int failed = 0) => RecordingSighting.Finished(Recording, Noon.AddHours(-1), seen, failed, Noon);

    private static RecordingDetection Detected(DateTime at, int rulesVersion = SegmentRules.Version)
        => RecordingDetection.Rehydrate(Recording, 1, SegmentDetectionState.NothingFound, [new SegmentSpan(TimeSpan.Zero, TimeSpan.FromMinutes(30), SegmentKind.Programme, 1)], 0, [], 1, at, at, rulesVersion);
}
