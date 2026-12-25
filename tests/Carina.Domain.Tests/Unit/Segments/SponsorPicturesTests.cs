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

    [Theory(DisplayName = "BR-CD-022: two sponsors' pictures in a row are taken off the end of a film when the film ends with the second, with the first, as it does when each episode has another second one, or anywhere in them")]
    [InlineData(131.5, 121)]
    [InlineData(131, 121)]
    [InlineData(128, 121)]
    [InlineData(126, 121)]
    [InlineData(121, 121)]
    [InlineData(120.5, 121)]
    [InlineData(120.4, 120.4)]
    [InlineData(131.6, 131.6)]
    [InlineData(140, 140)]
    public void TheSponsorsAreTakenOffTheEnd(double ends, double left)
        => Assert.Equal((60, left, ends), TakenOff(Stills.Cut(121, Changes).Cut(126, Changes).Cut(131, Changes), 60, ends));

    [Theory(DisplayName = "BR-CD-022: two sponsors' pictures in a row are taken off the start of a film when the film starts with the first, with the second or anywhere in them")]
    [InlineData(120.5, 131)]
    [InlineData(121, 131)]
    [InlineData(124, 131)]
    [InlineData(126, 131)]
    [InlineData(131, 131)]
    [InlineData(131.5, 131)]
    [InlineData(131.6, 131.6)]
    [InlineData(120.4, 120.4)]
    [InlineData(110, 110)]
    public void TheSponsorsAreTakenOffTheStart(double starts, double left)
        => Assert.Equal((left, 200, 200), TakenOff(Stills.Cut(121, Changes).Cut(126, Changes).Cut(131, Changes), starts, 200));

    [Theory(DisplayName = "BR-CD-022: up to four sponsors' pictures in a row are taken off a film together, and more in a row are the film's own")]
    [InlineData(2, true)]
    [InlineData(3, true)]
    [InlineData(4, true)]
    [InlineData(5, false)]
    [InlineData(9, false)]
    public void PicturesInARowAreTakenOffTogether(int pictures, bool sponsors)
    {
        const double From = 121;
        double to = From + (pictures * 5);
        SyntheticReadings readings = Enumerable.Range(0, pictures + 1).Aggregate(Readings.Still(110, to + 10), (stills, at) => stills.Cut(From + (at * 5), Changes));

        Assert.Equal((60, sponsors ? From : to, to), TakenOff(readings, 60, to));
        Assert.Equal((60, sponsors ? From : to - 5, to - 5), TakenOff(readings, 60, to - 5));
        Assert.Equal((sponsors ? to : From, 200, 200), TakenOff(readings, From, 200));
    }

    [Theory(DisplayName = "BR-CD-022: where a row of sponsors' pictures ends is told from anywhere in it and from half a second beside it")]
    [InlineData(120.4, null)]
    [InlineData(120.5, 131d)]
    [InlineData(126, 131d)]
    [InlineData(131.5, 131d)]
    [InlineData(131.6, null)]
    public void WhereTheRowEndsIsTold(double at, double? ends)
    {
        Assert.Equal(ends, SponsorPictures.EndOfTheRowAt(Stills.Cut(121, Changes).Cut(126, Changes).Cut(131, Changes).Evidence(), TimeSpan.FromSeconds(at))?.TotalSeconds);
        Assert.Throws<ArgumentNullException>(() => SponsorPictures.EndOfTheRowAt(null!, TimeSpan.FromSeconds(at)));
    }

    [Fact(DisplayName = "BR-CD-022: one still picture at the edge of a film stays with it, and nothing is taken off without readings or a film")]
    public void OnePictureStaysWithTheFilm()
    {
        Assert.Equal((60, 131, 131), TakenOff(Stills.Cut(126, Changes).Cut(131, Changes), 60, 131));
        Assert.Throws<ArgumentNullException>(() => SponsorPictures.TakenOff(null!, new ThemePlace(SegmentKind.Opening, TimeSpan.Zero, TimeSpan.FromSeconds(60))));
        Assert.Throws<ArgumentNullException>(() => SponsorPictures.TakenOff(Stills.Evidence(), null!));
    }

    [Theory(DisplayName = "BR-CD-014: a stretch is filled by still pictures when each of them lasts 5 seconds or a multiple, and there are two of them at least")]
    [InlineData(new double[] { 5 }, true)]
    [InlineData(new double[] { 10 }, true)]
    [InlineData(new double[] { 5, 10 }, true)]
    [InlineData(new double[0], false)]
    [InlineData(new double[] { 7 }, false)]
    [InlineData(new double[] { 5, 7 }, false)]
    [InlineData(new double[] { 4.7 }, false)]
    [InlineData(new double[] { 4.8 }, true)]
    [InlineData(new double[] { 5.2 }, true)]
    [InlineData(new double[] { 5.3 }, false)]
    [InlineData(new double[] { 9.8 }, true)]
    [InlineData(new double[] { 10.3 }, false)]
    [InlineData(new double[] { 2 }, false)]
    [InlineData(new double[] { 13 }, false)]
    public void StillPicturesFillAStretch(double[] changes, bool filled) => Assert.Equal(filled, Fill(Stills, changes));

    [Theory(DisplayName = "BR-CD-014: the 5 seconds are counted from the stretch's start, or from the last hard change within half a second of it")]
    [InlineData(0.3, 5.3, true)]
    [InlineData(0.3, 5.55, true)]
    [InlineData(0.3, 5.6, false)]
    [InlineData(0.3, 5, true)]
    [InlineData(0.45, 5.45, true)]
    [InlineData(0.5, 5.5, false)]
    [InlineData(-0.3, 4.7, true)]
    [InlineData(-0.5, 4.5, true)]
    [InlineData(-0.55, 4.45, false)]
    public void ThePicturesAreCountedFromWhereTheFirstOneStarts(double first, double second, bool filled) => Assert.Equal(filled, Fill(Stills, first, second));

    [Fact(DisplayName = "BR-CD-014: all the pictures are counted from the same start, and of several changes there from the last")]
    public void ThePicturesAreCountedFromOneStart()
    {
        Assert.True(Fill(Stills, 0.3, 5.3, 10.3));
        Assert.False(Fill(Stills, 0.45, 5.45, 10));
        Assert.True(Fill(Stills, -0.3, 0.4, 5.4));
        Assert.False(Fill(Stills, -0.4, 0.4, 4.6));
    }

    [Theory(DisplayName = "BR-CD-014: a picture that changes twice as the stretch starts, and never again, fills none")]
    [InlineData(0.3, 0.5)]
    [InlineData(0.4, 0.6)]
    public void APictureThatChangesAtTheStartAloneFillsNoStretch(double first, double second)
    {
        Assert.False(Fill(Stills, first, second));
        Assert.True(Fill(Stills, first, second, first + 5));
    }

    [Theory(DisplayName = "BR-CD-014: what changes within half a second of either end of the stretch belongs to its edge")]
    [InlineData(0.4, true)]
    [InlineData(0.5, false)]
    [InlineData(14.5, false)]
    [InlineData(14.6, true)]
    public void AChangeAtTheEdgeIsTheEdges(double at, bool filled)
    {
        Assert.Equal(filled, Fill(Stills, 5, at));
        Assert.False(Fill(Stills, at));
    }

    [Theory(DisplayName = "BR-CD-014: the pictures that fill a stretch are still while no more than a tenth of the frames move")]
    [InlineData(28, true)]
    [InlineData(29, false)]
    public void PicturesThatMoveFillNoStretch(int moving, bool filled)
    {
        SyntheticReadings readings = Stills;

        for (int frame = 1; frame <= moving; frame++)
        {
            readings.Cut(117 + (frame / (double)FramesASecond), Moves);
        }

        Assert.Equal(filled, Fill(readings, 5));
    }

    [Theory(DisplayName = "BR-CD-014: a frame moves from a change of 2 on, so the grain of a still picture is no movement")]
    [InlineData(1, true)]
    [InlineData(2, false)]
    public void TheGrainOfAStillPictureIsNoMovement(int change, bool filled)
    {
        SyntheticReadings readings = Stills;

        for (int frame = 1; frame < 15 * FramesASecond; frame++)
        {
            readings.Cut(110 + (frame / (double)FramesASecond), (change - 0.5) / 255);
        }

        Assert.Equal(filled, Fill(readings, 5));
    }

    [Fact(DisplayName = "BR-CD-014: a softer change makes no other picture, and without pictures or readings nothing is filled")]
    public void WithoutPicturesNothingIsFilled()
    {
        Assert.False(SponsorPictures.Fill(Stills.Cut(115, (SponsorPictures.HardChange - 1) / 255.0).Evidence(), TimeSpan.FromSeconds(110), TimeSpan.FromSeconds(125)));
        Assert.False(Fill(new SyntheticReadings(Length, reachSeconds: 100, framesASecond: FramesASecond), 5));
        Assert.Throws<ArgumentNullException>(() => SponsorPictures.Fill(null!, TimeSpan.Zero, TimeSpan.FromSeconds(15)));
    }

    private static bool Fill(SyntheticReadings readings, params double[] changes)
    {
        foreach (double at in changes)
        {
            readings.Cut(110 + at, Changes);
        }

        return SponsorPictures.Fill(readings.Evidence(), TimeSpan.FromSeconds(110), TimeSpan.FromSeconds(125));
    }

    private static (double Starts, double Ends, double SlotEnds) TakenOff(SyntheticReadings readings, double starts, double ends)
    {
        ThemePlace left = SponsorPictures.TakenOff(readings.Evidence(), new ThemePlace(SegmentKind.Opening, TimeSpan.FromSeconds(starts), TimeSpan.FromSeconds(ends)));

        return (left.Starts.TotalSeconds, left.Ends.TotalSeconds, left.SlotEnds.TotalSeconds);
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
