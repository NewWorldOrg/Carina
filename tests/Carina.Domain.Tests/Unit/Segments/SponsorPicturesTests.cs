using Carina.Domain.Segments;

using static Carina.Domain.Tests.Unit.Segments.ThemeScenes;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class SponsorPicturesTests
{
    private const double Changes = 0.2;

    private const double Moves = 1.5 / 255;

    private static SyntheticReadings Stills => Readings.Still(110, 135);

    [Fact(DisplayName = "BR-CD-022: two still pictures in a row of 5 seconds each, a hard change before, between and after them, are the sponsors' screen")]
    public void TwoStillPicturesAreTheSponsorsScreen() => Assert.Equal(121, Before(Stills, 121, 126, 131));

    [Theory(DisplayName = "BR-CD-022: each of the two pictures lasts 5 seconds within a quarter of a second")]
    [InlineData(120.7, 126, 131, false)]
    [InlineData(120.75, 126, 131, true)]
    [InlineData(121.25, 126, 131, true)]
    [InlineData(121.3, 126, 131, false)]
    [InlineData(120.7, 125.7, 131, false)]
    [InlineData(120.75, 125.75, 131, true)]
    [InlineData(121.25, 126.25, 131, true)]
    [InlineData(121.3, 126.3, 131, false)]
    [InlineData(120, 125.25, 130.5, true)]
    [InlineData(122, 126.75, 131.5, true)]
    public void EachPictureLastsFiveSeconds(double first, double second, double last, bool sponsors)
        => Assert.Equal(sponsors ? first : null, Before(Stills, first, second, last));

    [Theory(DisplayName = "BR-CD-022: the last change lies within half a second of where the song ends")]
    [InlineData(130.45, false)]
    [InlineData(130.5, true)]
    [InlineData(131.5, true)]
    [InlineData(131.55, false)]
    public void TheLastChangeLiesAtTheEndOfTheSong(double last, bool sponsors)
        => Assert.Equal(sponsors ? last - 10 : null, Before(Stills, last - 10, last - 5, last));

    [Fact(DisplayName = "BR-CD-022: one still picture of 5 seconds, which may be the last picture of the song itself, or one of 10 is no sponsors' screen")]
    public void OnePictureIsNoSponsorsScreen()
    {
        Assert.Null(Before(Stills, 126, 131));
        Assert.Null(Before(Stills, 121, 131));
    }

    [Fact(DisplayName = "BR-CD-022: a third picture of 5 seconds before the two stays with the song")]
    public void AThirdPictureStaysWithTheSong() => Assert.Equal(121, Before(Stills, 116, 121, 126, 131));

    [Theory(DisplayName = "BR-CD-022: a hard change is one of 20 or more from one picture to the next")]
    [InlineData(19, false)]
    [InlineData(20, true)]
    public void AHardChangeIsTwentyOrMore(int change, bool sponsors)
        => Assert.Equal(sponsors ? 121 : null, SponsorPictures.Before(Stills.Cut(121, (change - 0.5) / 255).Cut(126, (change - 0.5) / 255).Cut(131, (change - 0.5) / 255).Evidence(), TimeSpan.FromSeconds(131))?.TotalSeconds);

    [Fact(DisplayName = "BR-CD-022: a hard change inside a picture is another picture")]
    public void AHardChangeInsideIsAnotherPicture()
    {
        Assert.Null(Before(Stills, 121, 123, 126, 131));
        Assert.Null(Before(Stills, 121, 126, 128, 131));
    }

    [Theory(DisplayName = "BR-CD-022: a picture is still while no more than a quarter of its frames move")]
    [InlineData(121, 121, 24, true)]
    [InlineData(121, 121, 25, false)]
    [InlineData(121, 126, 24, true)]
    [InlineData(121, 126, 25, false)]
    [InlineData(120.95, 120.95, 25, true)]
    [InlineData(120.95, 120.95, 26, false)]
    public void APictureThatMovesIsNoSponsorsScreen(double first, double from, int moving, bool sponsors)
    {
        SyntheticReadings readings = Stills;

        for (int frame = 1; frame <= moving; frame++)
        {
            readings.Cut(from + (frame / (double)FramesASecond), Moves);
        }

        Assert.Equal(sponsors ? first : null, Before(readings, first, 126, 131));
    }

    [Fact(DisplayName = "BR-CD-022: a song that ends on moving pictures has no sponsors' screen, whatever changes in them every 5 seconds")]
    public void MovingPicturesAreNoSponsorsScreen() => Assert.Null(Before(Readings, 121, 126, 131));

    [Fact(DisplayName = "BR-CD-022: without pictures there is no sponsors' screen, and nothing is told without readings")]
    public void WithoutPicturesThereIsNone()
    {
        Assert.Null(Before(new SyntheticReadings(Length, reachSeconds: 100, framesASecond: FramesASecond), 121, 126, 131));
        Assert.Throws<ArgumentNullException>(() => SponsorPictures.Before(null!, TimeSpan.FromSeconds(131)));
    }

    private static double? Before(SyntheticReadings readings, params double[] changes)
    {
        foreach (double at in changes)
        {
            readings.Cut(at, Changes);
        }

        return SponsorPictures.Before(readings.Evidence(), TimeSpan.FromSeconds(131)) is { } from ? Math.Round(from.TotalSeconds, 3) : null;
    }
}
