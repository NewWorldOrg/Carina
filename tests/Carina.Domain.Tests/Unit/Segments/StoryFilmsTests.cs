using Carina.Domain.Segments;

using static Carina.Domain.Tests.Unit.Segments.ThemeScenes;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class StoryFilmsTests
{
    private static SyntheticReadings Elsewhere => Readings.Showing(0, Length, AnotherFilm);

    [Fact(DisplayName = "BR-CD-022: two recordings hold one story when their pictures are the same all along, and none when only a theme is")]
    public void TheSamePicturesAllAlongAreOneStory()
    {
        Assert.True(AreOne(Readings, Readings));
        Assert.False(AreOne(Readings, Elsewhere));
        Assert.False(AreOne(Readings, Elsewhere.ShowingAsHere(60, 150).ShowingAsHere(1600, 1690)));
    }

    [Theory(DisplayName = "BR-CD-022: one story is told by four of any five minutes that show the same pictures, so a theme of three minutes is none")]
    [InlineData(300, true)]
    [InlineData(240, true)]
    [InlineData(180, false)]
    public void FourOfFiveMinutesAreOneStory(double lasting, bool one)
        => Assert.Equal(one, AreOne(Readings, Elsewhere.ShowingAsHere(600, 600 + lasting)));

    [Theory(DisplayName = "BR-CD-022: one story is found however much later the other recording shows it, as adverts of another length lie before it")]
    [InlineData(700)]
    [InlineData(47.4)]
    [InlineData(-590)]
    public void OneStoryIsFoundWhereverItLies(double later)
        => Assert.True(AreOne(Readings, Elsewhere.ShowingAsHere(600, 900, later)));

    [Fact(DisplayName = "BR-CD-022: a programme shorter than five minutes is compared over its own length")]
    public void AShortProgrammeIsComparedOverItsLength()
    {
        SyntheticReadings Short() => new(150, framesASecond: FramesASecond);

        Assert.True(AreOne(Short(), Short()));
        Assert.True(AreOne(Short(), Short().Showing(0, 20, AnotherFilm)));
        Assert.False(AreOne(Short(), Short().Showing(0, 60, AnotherFilm)));
    }

    [Fact(DisplayName = "BR-CD-022: pictures that stand still tell no story")]
    public void StillPicturesTellNoStory()
    {
        SyntheticReadings still = Readings.Lit(0, Length, _ => 128);

        Assert.False(AreOne(still, still));
        Assert.False(AreOne(Readings, still));
    }

    [Fact(DisplayName = "BR-CD-022: a recording without pictures holds no story known from another")]
    public void ARecordingWithoutPicturesHoldsNoStory()
    {
        Assert.False(StoryFilms.AreOne([], Readings.Evidence().Frames));
        Assert.False(StoryFilms.AreOne(Readings.Evidence().Frames, []));
    }

    private static bool AreOne(SyntheticReadings one, SyntheticReadings other) => StoryFilms.AreOne(one.Evidence().Frames, other.Evidence().Frames);
}
