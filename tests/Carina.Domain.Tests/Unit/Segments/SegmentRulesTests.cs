using Carina.Domain.Segments;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class SegmentRulesTests
{
    private const SegmentKind Programme = SegmentKind.Programme;

    private const SegmentKind Break = SegmentKind.Break;

    private const SegmentKind Opening = SegmentKind.Opening;

    private const SegmentKind Ending = SegmentKind.Ending;

    [Fact(DisplayName = "BR-CD-020: the numbers openings and endings are decided by belong to the version of the rules: whoever changes one raises the version, which has every recording kept detected again")]
    public void TheNumbersBelongToTheVersion()
    {
        TimeSpan[] byLength =
        [
            ThemesByLength.Length, ThemesByLength.ByPictureWithin, ThemesByLength.BySoundWithin, ThemesByLength.SilentHead, ThemesByLength.ShortestQuiet,
            ThemesByLength.LongestQuiet, ThemesByLength.BesideTheQuiet, ThemesByLength.SponsorWithin,
        ];
        TimeSpan[] bySong =
        [
            ThemesBySong.LongestCall, ThemesBySong.JoinedWithin, ThemesBySong.Shortest, ThemesBySong.Longest, ThemesBySong.BeforeTheSong,
            ThemesBySong.AfterTheSong, ThemesBySong.ShortestQuiet, ThemesBySong.LongestQuiet, ThemesBySong.ApartFromACut,
        ];
        TimeSpan[] around =
        [
            ProgrammeSpan.OutsideTheGuide, ProgrammeSpan.ThemesWithin, ThemeSurroundings.MostInAdverts, ThemeSurroundings.BesideAnAdvert,
            ThemeSurroundings.BesideTheRecordingsEdge, ThemePlace.SameWithin,
        ];
        TimeSpan[] byFilm =
        [
            ThemesByFilm.Shortest, ThemesByFilm.ShortestEnding, ThemesByFilm.Longest, ThemesByFilm.SongBeside, ProgrammeSpan.FilmsWithinAtMost, EpisodesAround.Within,
            FilmLight.Window, FilmsInBoth.Step, FilmsInBoth.WindowsApart, FilmsInBoth.OneLaterWithin, FilmsInBoth.BesideAnAdvert, FilmSeconds.Step,
            ThemesByFilm.ShortestQuiet, ThemesByFilm.LongestQuiet, ThemesByFilm.LongestTitle,
        ];
        TimeSpan[] stories = [StoryFilms.Longest, StoryFilms.Step];
        TimeSpan[] voices = [EpisodeVoice.SoundBesidePictures, ThemePlace.BesideAVoice, ThemePlace.ShortestWithoutVoices];
        TimeSpan[] sponsors = [SponsorPictures.Each, SponsorPictures.EachWithin, SponsorPictures.EndsWithin];
        TimeSpan[] byCaption = [ThemesByCaption.Shortest, ThemesByCaption.Longest, ThemesByCaption.AwayFromAdverts];
        TimeSpan[] songsEnd =
        [
            SongEdges.BeforeTheLogoReturns, SongEdges.LastChangeBeforeTheLogoStays, SongEdges.LogoStaysGoneFor, SongEdges.LogoReturnsWithin, SongEdges.LogoLookedForWithin, SongEdges.ShortestSilenceAtTheEnd,
            SongEdges.SilenceBeforeTheEnd, SongEdges.SilenceAfterTheEnd, SongEdges.AdvertsAfterTheEnd, SongEdges.JoinedWithin, SongEdges.VoiceBeforeItsWords,
        ];
        TimeSpan[] songsStart = [SongEdges.ShortestSilenceAtTheStart, SongEdges.SilenceAfterTheStart, SongEdges.VoiceAfterItsWords];
        TimeSpan[] songsEither = [SongEdges.OneEdgeWithin, SongEdges.BesideTheLine, SongEdges.BesideAFrame];

        Assert.Equal(7, SegmentRules.Version);
        Assert.Equal([90, 0.15, 0.25, 0.5, 0.3, 5, 0.05, 0.5], byLength.Select(length => length.TotalSeconds));
        Assert.Equal([5, 10], ThemesByLength.Sponsors.Select(length => length.TotalSeconds));
        Assert.Equal([12, 0.3, 59, 180, 1.5, 2.5, 0.15, 5, 0.5], bySong.Select(length => length.TotalSeconds));
        Assert.Equal([15, 360, 1, 1, 2, 1], around.Select(length => length.TotalSeconds));
        Assert.Equal([20, 40, 180, 5, 1200, 92 * 24 * 3600, 5, 0.2, 2, 1, 0.3, 0.05, 0.3, 5, 16], byFilm.Select(length => length.TotalSeconds));
        Assert.Equal((1d / 3, 0.25, 2, 2, 3), (ProgrammeSpan.FilmsWithinItsPart, ThemesByFilm.MostOfTheProgramme, ThemesByFilm.EpisodesShowingIt, EpisodesAround.EachWay, ThemesByFilm.MostPicturesBeforeTheTheme));
        Assert.Equal((3, 10, 10, 12, 60), (FilmsInBoth.FewestWindows, FilmsInBoth.MostFilms, FilmsInBoth.FewestSecondsAlike, FilmsInBoth.LaterStepsEachWay, (int)(TimeSpan.FromSeconds(1) / FilmsInBoth.LaterStep)));
        Assert.Equal((0.8f, 2f, 1f, 3f, 3), (FilmLight.MovesAlike, FilmLight.LeastMoved, FilmSeconds.LeastMoved, FilmSeconds.Near, FilmSeconds.SettledFor));
        Assert.Equal((8, 5), (FilmSeconds.UnlikeThatEndIt, FilmSeconds.MostStillBeside));
        Assert.Equal([300, 0.2], stories.Select(length => length.TotalSeconds));
        Assert.Equal((0.8, 0.8), (StoryFilms.LeastCompared, StoryFilms.LeastAlike));
        Assert.Equal([1, 0.5, 10], voices.Select(length => length.TotalSeconds));
        Assert.Equal((0.25, 0.5, 2f, 2, 3), (EpisodeVoice.MostUnlike, EpisodeVoice.Unrelated, EpisodeVoice.LeastMoved, EpisodeVoice.FewestSeconds, EpisodeVoice.LongestPause));
        Assert.Equal([5, 0.25, 0.5], sponsors.Select(length => length.TotalSeconds));
        Assert.Equal([11.5, 180, 1], byCaption.Select(length => length.TotalSeconds));
        Assert.Equal((0.92, 60), (ThemesByCaption.LeastReadable, ThemesByCaption.FewestSecondsInTheMiddle));
        Assert.Equal([1.6, 10, 3, 3, 6, 0.5, 0.2, 4, 1.5, 4, 1.5], songsEnd.Select(length => length.TotalSeconds));
        Assert.Equal([0.8, 0.5, 0.5], songsStart.Select(length => length.TotalSeconds));
        Assert.Equal([0.6, 0.3, 0.1], songsEither.Select(length => length.TotalSeconds));
        Assert.Equal((0.6, 4, 3, 1, 2), (SongEdges.LeastGone, SongEdges.SecondsOfTheLogo, SongEdges.FewestSecondsShown, SongEdges.MostSecondsShownOnceGone, SongEdges.FewestSecondsShownAtTheStart));
        Assert.Equal((7, 6, 3), (SongEdges.SecondsTheLogoStays, SongEdges.FewestSecondsShownAsItStays, SongEdges.MostSecondsLostAsItReturns));
        Assert.Equal((10d, 6d, 0.1), (DyingSound.LeastFallen, DyingSound.MostRisen, DyingSound.Step.TotalSeconds));
        Assert.Equal((50, 35, 20), (SongEdges.ChangeAsTheLogoReturns, SongEdges.ChangeAsTheLogoLeaves, SongEdges.ChangeInASilence));
        Assert.Equal((20, 2, 0.25, 0.1, 4), (SponsorPictures.HardChange, SponsorPictures.Moving, SponsorPictures.MostMoving, SponsorPictures.MostMovingInAll, SponsorPictures.MostInARow));
        Assert.Equal((8, -70d, -90d, -50d), (ThemesByLength.LeastChange, ThemesByLength.QuietDbfs, ThemesBySong.QuietDbfs, ThemesByFilm.QuietDbfs));
        Assert.Equal((-55d, 0.10, 0.30), (BoundaryCandidates.SilenceDbfs, BoundaryCandidates.BlackLevel, BoundaryCandidates.SceneChange));
    }

    [Fact(DisplayName = "BR-CD-023: what the rules decided is told with a probability of 1, and everything between is the programme with none")]
    public void TheRestIsTheProgramme()
        => Assert.Equal(
            [
                (0d, 60d, Programme, null), (60d, 150d, Opening, 1d), (150d, 210d, Break, 1d),
                (210d, 1600d, Programme, null), (1600d, 1690d, Ending, 1d), (1690d, 1800d, Programme, null),
            ],
            Told([Advert(150, 210)], [Theme(Opening, 60, 150), Theme(Ending, 1600, 1690)]));

    [Fact(DisplayName = "BR-CD-029: what was learned is told with the chance it was learned at, on both sides of the adverts in it")]
    public void WhatWasLearnedIsToldWithItsChance()
        => Assert.Equal(
            [
                (0d, 60d, Programme, null), (60d, 90d, Opening, 0.75), (90d, 120d, Break, 1d), (120d, 150d, Opening, 0.75),
                (150d, 1600d, Programme, null), (1600d, 1690d, Ending, 1d), (1690d, 1800d, Programme, null),
            ],
            Told([Advert(90, 120)], [Theme(Opening, 60, 150) with { Chance = 0.75 }, Theme(Ending, 1600, 1690)]));

    [Fact(DisplayName = "BR-CD-023: with nothing decided the whole recording is the programme, and what reaches an edge of the recording leaves none there")]
    public void WhatReachesTheEdgesLeavesNoProgrammeThere()
    {
        Assert.Equal([(0d, 1800d, Programme, null)], Told([], []));
        Assert.Equal([(0d, 60d, Break, 1d), (60d, 1700d, Programme, null), (1700d, 1800d, Break, 1d)], Told([Advert(0, 60), Advert(1700, 1800)], []));
    }

    [Fact(DisplayName = "BR-CD-023: a stretch of adverts stays one whatever is decided over it")]
    public void AdvertsWinOverAnythingElse()
    {
        Assert.Equal(
            [(0d, 60d, Programme, null), (60d, 90d, Opening, 1d), (90d, 120d, Break, 1d), (120d, 150d, Opening, 1d), (150d, 1800d, Programme, null)],
            Told([Advert(90, 120)], [Theme(Opening, 60, 150)]));
        Assert.Equal(
            [(0d, 30d, Programme, null), (30d, 61d, Break, 1d), (61d, 149d, Opening, 1d), (149d, 180d, Break, 1d), (180d, 1800d, Programme, null)],
            Told([Advert(30, 61), Advert(149, 180)], [Theme(Opening, 60, 150)]));
    }

    [Fact(DisplayName = "the edges are told to a hundredth of a second")]
    public void TheEdgesAreToldToAHundredth()
        => Assert.Equal(
            [(0d, 60.12, Programme), (60.12, 150.35, Opening), (150.35, 1800.006, Programme)],
            Laid(Theme(Opening, 60.1234, 150.3456), 1800.006));

    [Theory(DisplayName = "an edge less than a hundredth of a second before the recording's end is that end, so that no stretch is left there that a hundredth cannot tell")]
    [InlineData(1800.0055, 1800.006, true)]
    [InlineData(1800, 1800.004, true)]
    [InlineData(1799.996, 1800.004, true)]
    [InlineData(1799.996, 1800.009, true)]
    [InlineData(1799.99, 1800, false)]
    [InlineData(1799.99, 1800.004, false)]
    [InlineData(1799.994, 1800, false)]
    public void NoStretchIsShorterThanAHundredth(double ends, double length, bool reaches)
    {
        (double Starts, double Ends, SegmentKind Kind)[] laid = Laid(Theme(Ending, 1710, ends), length);

        Assert.Equal(reaches ? [(0d, 1710d, Programme), (1710d, length, Ending)] : [(0d, 1710d, Programme), (1710d, 1799.99, Ending), (1799.99, length, Programme)], laid);
        Assert.All(laid, stretch => Assert.True(Math.Round(stretch.Starts, 2) < Math.Round(stretch.Ends, 2)));
    }

    [Fact(DisplayName = "nothing is told without what was decided")]
    public void NothingIsToldWithoutWhatWasDecided()
    {
        Assert.Throws<ArgumentNullException>(() => SegmentRules.Spans(null!, [], TimeSpan.FromSeconds(1800)));
        Assert.Throws<ArgumentNullException>(() => SegmentRules.Spans([], null!, TimeSpan.FromSeconds(1800)));
    }

    private static AdvertStretch Advert(double starts, double ends) => new(TimeSpan.FromSeconds(starts), TimeSpan.FromSeconds(ends));

    private static ThemePlace Theme(SegmentKind kind, double starts, double ends) => new(kind, TimeSpan.FromSeconds(starts), TimeSpan.FromSeconds(ends));

    private static (double Starts, double Ends, SegmentKind Kind)[] Laid(ThemePlace theme, double length)
        => [.. SegmentRules.Spans([], [theme], TimeSpan.FromSeconds(length)).Select(span => (span.Starts.TotalSeconds, span.Ends.TotalSeconds, span.Kind))];

    private static (double Starts, double Ends, SegmentKind Kind, double? Probability)[] Told(IReadOnlyList<AdvertStretch> adverts, IReadOnlyList<ThemePlace> themes)
        => [.. SegmentRules.Spans(adverts, themes, TimeSpan.FromSeconds(1800)).Select(span => (span.Starts.TotalSeconds, span.Ends.TotalSeconds, span.Kind, span.Probability))];
}
