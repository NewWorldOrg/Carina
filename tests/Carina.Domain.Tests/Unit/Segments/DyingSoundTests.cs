using Carina.Domain.Segments;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class DyingSoundTests
{
    private const double Starts = 20;

    private const double Ends = 60;

    private const byte Loud = SyntheticReadings.Loud;

    private static SyntheticReadings Song => new SyntheticReadings(100).Quiet(Ends, 100, SyntheticReadings.DiedAway);

    [Theory(DisplayName = "BR-CD-038: a song has died away while the sound after it is at least 10 dB below the song's own level")]
    [InlineData(60, 100)]
    [InlineData(59, 60)]
    public void ASongDiesAwayTenDecibels(byte level, double until)
        => AssertUntil(until, new SyntheticReadings(100).Quiet(Ends, 100, level));

    [Theory(DisplayName = "BR-CD-038: a sound more than 6 dB above the quietest since the song's end is another one, however low it is")]
    [InlineData(78, 100)]
    [InlineData(77, 70)]
    public void ASoundThatRisesIsAnother(byte level, double until)
        => AssertUntil(until, new SyntheticReadings(100).Quiet(Ends, 65, 70).Quiet(65, 70, 90).Quiet(70, 100, level));

    [Theory(DisplayName = "BR-CD-038: whatever is quieter than a silence is as quiet as one, so a noise 6 dB above that is still the same quiet")]
    [InlineData(98, 100)]
    [InlineData(97, 70)]
    public void ASilenceIsAsQuietAsItGets(byte level, double until)
        => AssertUntil(until, new SyntheticReadings(100).Quiet(Ends, 70).Quiet(70, 100, level));

    [Fact(DisplayName = "BR-CD-038: a single reading of 0.02 of a second is enough to be another sound, and it is told where it starts")]
    public void AnotherSoundIsToldWhereItStarts()
    {
        AssertUntil(63.46, Song.Quiet(63.46, 63.48, Loud));
        AssertUntil(60, Song.Quiet(60, 60.02, Loud));
    }

    [Fact(DisplayName = "BR-CD-038: a song's level is the middle one of the loudest readings of its tenths of a second")]
    public void TheLevelOfASongIsItsMiddleOne()
    {
        AssertUntil(100, new SyntheticReadings(100).Quiet(20, 39.8, 120).Quiet(Ends, 100, 60));
        AssertUntil(60, new SyntheticReadings(100).Quiet(20, 40.2, 120).Quiet(Ends, 100, 60));
    }

    [Theory(DisplayName = "BR-CD-038: what was heard is known no further than where sound was lost after the song, and what was lost in the song changes nothing")]
    [InlineData(63, 65, 63)]
    [InlineData(59, 61, 60)]
    [InlineData(50, 52, 100)]
    [InlineData(58, 60, 100)]
    public void LostSoundHasNotDiedAway(double from, double to, double until) => AssertUntil(until, Song.Lost(from, to));

    [Fact(DisplayName = "BR-CD-038: where no level was kept nothing is known to have died away")]
    public void WithoutALevelNothingDiesAway()
    {
        SegmentEvidence whole = Song.Evidence();

        AssertUntil(80, Kept(80));
        AssertUntil(60, Kept(60));
        AssertUntil(60, Kept(40));
        AssertUntil(60, Kept(0));

        SegmentEvidence Kept(double seconds) => SegmentEvidence.Of(whole.Length, whole.Loudness[..(int)Math.Round(seconds / 0.02)], [], [], [], [], [], []);
    }

    [Fact(DisplayName = "nothing is told without readings")]
    public void NothingIsToldWithoutReadings() => Assert.Throws<ArgumentNullException>(() => DyingSound.Until(null!, TimeSpan.Zero, TimeSpan.FromSeconds(1)));

    private static void AssertUntil(double until, SyntheticReadings readings) => AssertUntil(until, readings.Evidence());

    private static void AssertUntil(double until, SegmentEvidence evidence)
        => Assert.Equal(until, DyingSound.Until(evidence, TimeSpan.FromSeconds(Starts), TimeSpan.FromSeconds(Ends)).TotalSeconds, 0.001);
}
