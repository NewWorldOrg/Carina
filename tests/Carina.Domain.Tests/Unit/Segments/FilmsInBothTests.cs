using Carina.Domain.Segments;
using Carina.TestSupport;

using static Carina.Domain.Tests.Unit.Segments.ThemeScenes;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class FilmsInBothTests
{
    private const double Within = 0.6;

    private const double Minutes = 600;

    private const double Hard = 0.5;

    private static SyntheticReadings Here => new(Minutes, framesASecond: FramesASecond);

    private static SyntheticReadings Elsewhere => Here.Showing(0, Minutes, AnotherFilm);

    [Theory(DisplayName = "BR-CD-022: the film two recordings show is found from its first picture to its last, with how much later the other shows it")]
    [InlineData(0)]
    [InlineData(300)]
    [InlineData(-50)]
    [InlineData(47.35)]
    [InlineData(-3.15)]
    public void TheFilmBothShowIsFound(double later)
    {
        FilmInBoth film = Assert.Single(Found(Here, Elsewhere.ShowingAsHere(60, 140, later)));

        AssertLies(60, 140, film);
        Assert.Equal(later, film.Later.TotalSeconds, 0.06);
        Assert.InRange(film.Alike, 78, 81);
    }

    [Fact(DisplayName = "BR-CD-022: recordings of different pictures show no film in both, and neither does one without pictures")]
    public void DifferentPicturesShareNoFilm()
    {
        Assert.Empty(Found(Here, Elsewhere));
        Assert.Empty(Found(Here, FilmTrack.Of([], TimeSpan.Zero, TimeSpan.FromSeconds(Minutes))));
        Assert.Empty(FilmsInBoth.Find(FilmTrack.Of([], TimeSpan.Zero, TimeSpan.FromSeconds(Minutes)), Track(Here), []));
        Assert.Empty(Found(Here, FilmTrack.Of(Here.Evidence().Frames, TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(64))));
    }

    [Theory(DisplayName = "BR-CD-022: a film is told by ten seconds alike or more")]
    [InlineData(80, true)]
    [InlineData(72, true)]
    [InlineData(68, false)]
    public void TenSecondsAlikeTellAFilm(double until, bool found)
        => Assert.Equal(found, Found(Here, Elsewhere.ShowingAsHere(60, until)).Count > 0);

    [Fact(DisplayName = "BR-CD-022: other pictures for a few seconds leave it one film, and more than that end it, as the next episode's preview does between an ending and an announcement")]
    public void OtherPicturesForLongerEndTheFilm()
    {
        AssertLies(60, 140, Assert.Single(Found(Here, Elsewhere.ShowingAsHere(60, 140).Showing(90, 96, AnotherFilm))));
        AssertBoth((60, 120), (135, 165), Found(Here, Elsewhere.ShowingAsHere(60, 165).Showing(120, 135, AnotherFilm)));
        AssertBoth((95, 160), (60, 80), Found(Here, Elsewhere.ShowingAsHere(60, 160).Showing(80, 95, AnotherFilm)));

        static void AssertBoth((double Starts, double Ends) longer, (double Starts, double Ends) shorter, IReadOnlyList<FilmInBoth> films)
        {
            Assert.Equal(2, films.Count);
            AssertLies(longer.Starts, longer.Ends, films[0]);
            AssertLies(shorter.Starts, shorter.Ends, films[1]);
            Assert.Equal(films[0].Later, films[1].Later);
        }
    }

    [Fact(DisplayName = "BR-CD-022: a picture that is brighter, or shows less contrast, all along is the same film")]
    public void ABrighterPictureIsTheSameFilm()
    {
        AssertLies(60, 140, Assert.Single(Found(Here, Elsewhere.Lit(60, 140, second => (byte)(SyntheticFilm.BrightnessAt(second) + 40)))));
        AssertLies(60, 140, Assert.Single(Found(Here, Elsewhere.Lit(60, 140, second => (byte)(SyntheticFilm.BrightnessAt(second) / 2)))), 1.5);
    }

    [Fact(DisplayName = "BR-CD-022: pictures that stand still alike belong to the film they lie in, and beside it for five seconds at most, and make none alone")]
    public void PicturesStandingStillBelongToTheFilmBeside()
    {
        SyntheticReadings Still(SyntheticReadings readings, double from, double to, byte light = 90) => readings.Lit(from, to, _ => light);

        AssertLies(60, 140, Assert.Single(Found(Still(Here, 80, 110), Still(Elsewhere.ShowingAsHere(60, 140), 80, 110))));
        AssertLies(60, 144, Assert.Single(Found(Still(Here, 140, 144), Still(Elsewhere.ShowingAsHere(60, 140), 140, 144))));
        AssertLies(60, 145, Assert.Single(Found(Still(Here, 140, 170), Still(Elsewhere.ShowingAsHere(60, 140), 140, 170))));
        AssertLies(55, 140, Assert.Single(Found(Still(Here, 30, 60), Still(Elsewhere.ShowingAsHere(60, 140), 30, 60))));
        AssertLies(60, 140, Assert.Single(Found(Still(Here, 140, 150), Still(Elsewhere.ShowingAsHere(60, 140), 140, 150, 97))));
        Assert.Empty(Found(Still(Here, 60, 140), Still(Elsewhere, 60, 140)));
    }

    [Fact(DisplayName = "BR-CD-022: a film never reaches over adverts, and an advert both recordings show is none")]
    public void AFilmDoesNotReachOverAdverts()
    {
        AdvertStretch adverts = Stretch(100, 130);

        AssertLies(60, 100, Found(Here, Elsewhere.ShowingAsHere(60, 150), adverts)[0]);
        Assert.Empty(Found(Here, Elsewhere.ShowingAsHere(100, 130), adverts));
    }

    [Fact(DisplayName = "BR-CD-022: of films shown in another order, each is found")]
    public void FilmsInAnotherOrderAreEachFound()
    {
        IReadOnlyList<FilmInBoth> films = Found(Here, Elsewhere.ShowingAsHere(60, 140, 300).ShowingAsHere(400, 440, -300));

        Assert.Equal(2, films.Count);
        AssertLies(60, 140, films[0]);
        AssertLies(400, 440, films[1]);
    }

    [Fact(DisplayName = "BR-CD-022: ten films are found in two recordings, so that several longer ones leave a short one found")]
    public void SeveralLongerFilmsLeaveAShortOneFound()
    {
        SyntheticReadings there = Enumerable.Range(0, 5).Aggregate(Elsewhere.ShowingAsHere(10, 40), (readings, film) => readings.ShowingAsHere(60 + (film * 100), 140 + (film * 100), 5 * (film + 1) % 17));
        IReadOnlyList<FilmInBoth> films = Found(Here, there);

        Assert.Equal(6, films.Count);
        AssertLies(10, 40, films[^1]);
    }

    [Theory(DisplayName = "BR-CD-022: two films are mostly one when half of the longer is in both")]
    [InlineData(60, 100, true)]
    [InlineData(80, 160, true)]
    [InlineData(100, 140, true)]
    [InlineData(100.2, 140.2, false)]
    [InlineData(20, 100, true)]
    [InlineData(19, 100, false)]
    [InlineData(200, 280, false)]
    public void FilmsAreMostlyOne(double starts, double ends, bool one)
    {
        Assert.Equal(one, Film(60, 140).IsMostly(Film(starts, ends)));
        Assert.Equal(one, Film(starts, ends).IsMostly(Film(60, 140)));
    }

    [Theory(DisplayName = "BR-CD-022: two films lie apart when they share no picture and the other recording shows them with another time between them")]
    [InlineData(140, 160, 1, true)]
    [InlineData(140, 160, -30, true)]
    [InlineData(140, 160, 0.9, false)]
    [InlineData(139, 160, 30, false)]
    [InlineData(20, 60, 1, true)]
    public void FilmsLieApart(double starts, double ends, double later, bool apart)
    {
        Assert.Equal(apart, Film(60, 140).IsApartFrom(Film(starts, ends, later)));
        Assert.Equal(apart, Film(starts, ends, later).IsApartFrom(Film(60, 140)));
        Assert.Throws<ArgumentNullException>(() => Film(60, 140).IsApartFrom(null!));
        Assert.Throws<ArgumentNullException>(() => Film(60, 140).IsMostly(null!));
    }

    [Theory(DisplayName = "BR-CD-022: a film starts and ends where both recordings cut hard within a twentieth of a second, so that story pictures standing still beside it are none of it, and a cut of one of them tells nothing")]
    [InlineData(0, 0d, 60, 140)]
    [InlineData(47.35, 47.35, 60, 140)]
    [InlineData(0, 0.05, 60, 140)]
    [InlineData(0, -0.05, 60, 140)]
    [InlineData(0, 0.1, 56, 144)]
    [InlineData(0, 0.4, 56, 144)]
    [InlineData(0, null, 56, 144)]
    public void TheFilmStartsAndEndsWhereBothCut(double later, double? cutsLater, double starts, double ends)
    {
        SyntheticReadings here = Cut(Here.Lit(56, 60, _ => 90).Lit(140, 144, _ => 90), 0);
        SyntheticReadings there = Elsewhere.ShowingAsHere(60, 140, later).Lit(56 + later, 60 + later, _ => 90).Lit(140 + later, 144 + later, _ => 90);

        AssertLies(starts, ends, Assert.Single(Found(here, cutsLater is { } at ? Cut(there, at) : there)));

        static SyntheticReadings Cut(SyntheticReadings readings, double later) => readings.Cut(60 + later, Hard).Cut(140 + later, Hard);
    }

    [Theory(DisplayName = "BR-CD-022: the cut of both that starts a film may lie five seconds inside what looks alike, as long as the pictures before it hardly move")]
    [InlineData(64, true, 64)]
    [InlineData(66, true, 60)]
    [InlineData(64, false, 60)]
    public void WhatHardlyMovesBeforeTheCutIsNoneOfTheFilm(double cut, bool hardlyMoves, double starts)
    {
        AssertLies(starts, 140, Assert.Single(Found(Shown(Here), Shown(Elsewhere.ShowingAsHere(60, 140)))));

        SyntheticReadings Shown(SyntheticReadings readings) => (hardlyMoves ? readings.Lit(60, cut, second => (byte)(90 + (3 * ((int)Math.Round(second * 10) % 2)))) : readings).Cut(cut, Hard);
    }

    [Fact(DisplayName = "BR-CD-022: of two cuts of both the first starts the film, as that before a title standing still, and it does so where the first pictures differ")]
    public void TheFirstCutOfBothStartsTheFilm()
    {
        AssertLies(60, 140, Assert.Single(Found(Titled(Here), Titled(Elsewhere.ShowingAsHere(60, 140)))), 0.1);
        AssertLies(60, 140, Assert.Single(Found(Here.Cut(60, Hard), Elsewhere.ShowingAsHere(60, 140).Showing(60, 60.5, AnotherFilm).Cut(60, Hard))), 0.1);

        static SyntheticReadings Titled(SyntheticReadings readings) => readings.Lit(60, 64, _ => 90).Cut(60, Hard).Cut(64, Hard);
    }

    [Theory(DisplayName = "BR-CD-022: a cut inside the adverts before a film does not start it, and that at their end does")]
    [InlineData(59.4, 60, 60)]
    [InlineData(60.35, 60.4, 60.35)]
    public void ACutInsideTheAdvertsStartsNoFilm(double cut, double advertsEnd, double starts)
        => AssertLies(starts, 140, Assert.Single(Found(Shown(Here, cut), Shown(Elsewhere.ShowingAsHere(starts, 140), cut), Stretch(30, advertsEnd))), 0.1);

    private static SyntheticReadings Shown(SyntheticReadings readings, double cut) => readings.Cut(cut, Hard).Cut(61.6, Hard);

    private static FilmInBoth Film(double starts, double ends, double later = 0) => new(TimeSpan.FromSeconds(starts), TimeSpan.FromSeconds(ends), TimeSpan.FromSeconds(later), 20, 20);

    private static void AssertLies(double starts, double ends, FilmInBoth film, double within = Within)
    {
        Assert.Equal(starts, film.Starts.TotalSeconds, within);
        Assert.Equal(ends, film.Ends.TotalSeconds, within);
    }

    private static AdvertStretch Stretch(double starts, double ends) => new(TimeSpan.FromSeconds(starts), TimeSpan.FromSeconds(ends));

    private static FilmTrack Track(SyntheticReadings readings) => FilmTrack.Of(readings.Evidence().Frames, TimeSpan.Zero, TimeSpan.FromSeconds(Minutes));

    private static IReadOnlyList<FilmInBoth> Found(SyntheticReadings here, SyntheticReadings there, params AdvertStretch[] adverts) => FilmsInBoth.Find(Track(here), Track(there), adverts);

    private static IReadOnlyList<FilmInBoth> Found(SyntheticReadings here, FilmTrack there) => FilmsInBoth.Find(Track(here), there, []);
}
