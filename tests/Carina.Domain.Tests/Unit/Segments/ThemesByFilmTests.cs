using Carina.Domain.Segments;

using static Carina.Domain.Tests.Unit.Segments.ThemeScenes;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class ThemesByFilmTests
{
    private const SegmentKind Opening = SegmentKind.Opening;

    private const SegmentKind Ending = SegmentKind.Ending;

    private const double Minutes = 600;

    private const double Starts = 10;

    private const double Ends = 590;

    private static SyntheticReadings Here => new(Minutes, framesASecond: FramesASecond);

    private static SyntheticReadings Starting => Here.Silent(12);

    [Fact(DisplayName = "BR-CD-022: the film another episode shows near its start too is the opening, and the one near its end the ending, wherever it lies there")]
    public void TheFilmOfAnotherEpisodeIsATheme()
    {
        AssertFound([(Opening, 60, 110), (Ending, 500, 560)], Another(1, (60, 110, 0), (500, 560, 0)));
        AssertFound([(Opening, 60, 110), (Ending, 500, 560)], Another(1, (60, 110, 45), (500, 560, -70)));
        AssertFound([], Another(1));
        AssertFound([]);
    }

    [Fact(DisplayName = "BR-CD-022: a film at the end of one episode and at the start of the other, as the last scene shown again, is no theme")]
    public void TheLastSceneShownAgainIsNoTheme()
    {
        AssertFound([], Another(1, (500, 560, -460)));
        AssertFound([], Another(1, (20, 70, 500)));
    }

    [Theory(DisplayName = "BR-CD-022: a film is a theme when two of the episodes compared show it, or the only one")]
    [InlineData(1, 1, true)]
    [InlineData(1, 2, false)]
    [InlineData(2, 2, true)]
    [InlineData(1, 3, false)]
    [InlineData(2, 3, true)]
    [InlineData(1, 4, false)]
    [InlineData(2, 4, true)]
    public void TwoEpisodesShowIt(int showing, int compared, bool found) => AssertFound(found ? [(Opening, 60, 110)] : [], Showing(showing, compared));

    [Theory(DisplayName = "BR-CD-022: an episode whose recording does not reach over the part a theme may lie in is not counted among those compared, unless it shows the film")]
    [InlineData(0, 440, true)]
    [InlineData(0, 574, true)]
    [InlineData(0, 576, false)]
    [InlineData(400, 600, true)]
    [InlineData(200, 600, false)]
    public void ARecordingCutOffIsNoEpisodeWithoutTheTheme(double from, double to, bool found)
    {
        OtherEpisode cut = Kept(Another(2), from, to);

        AssertFound(found ? [(Ending, 500, 560)] : [], Another(1, (500, 560, 0)), cut);
        AssertFound([(Ending, 500, 560)], Another(1, (500, 560, 0)), Kept(Another(2, (500, 560, 0)), from, Math.Max(to, 565)));
    }

    [Theory(DisplayName = "BR-CD-022: a recording that starts more than fifteen seconds into the programme does not count among those compared for the opening")]
    [InlineData(24, false)]
    [InlineData(26, true)]
    public void ARecordingStartedLateIsNoEpisodeWithoutTheOpening(double from, bool found)
        => AssertFound(found ? [(Opening, 60, 110)] : [], Another(1, (60, 110, 0)), Kept(Another(2), from, Minutes));

    [Theory(DisplayName = "BR-CD-022: a film near the end lasts 40 seconds or more, as an announcement of the programme's own may last 30 and stays the programme, and one with a song known to be the ending's 20 seconds")]
    [InlineData(500, 539, false, false)]
    [InlineData(500, 541, false, true)]
    [InlineData(500, 519, true, false)]
    [InlineData(500, 521, true, true)]
    public void AnEndingLastsLongerThanAnAnnouncement(double from, double to, bool heard, bool found)
        => Assert.Equal(found, Found(Here, heard ? [Song(Ending, 490, 550)] : [], Another(1, (from, to, 0))).Count > 0);

    [Fact(DisplayName = "BR-CD-022: a film too short to be a theme does not keep a longer one that fewer episodes show from being taken")]
    public void AShortFilmLeavesTheThemeDecided()
    {
        AssertFound([(Ending, 440, 500)], Another(1, (440, 500, 0), (540, 570, 5)), Another(2, (440, 500, 0), (540, 570, 5)), Another(3, (540, 570, 5)));
        AssertFound([(Opening, 60, 110)], Another(1, (20, 35, 5), (60, 110, 0)), Another(2, (20, 35, 5), (60, 110, 0)), Another(3, (20, 35, 5)));
    }

    [Theory(DisplayName = "BR-CD-022: a film with a song known to be the theme's over most of it needs one episode that shows it, however many are compared")]
    [InlineData(1, 60, 110, true)]
    [InlineData(1, 84, 110, true)]
    [InlineData(1, 87, 160, false)]
    [InlineData(1, 200, 260, false)]
    [InlineData(0, 60, 110, false)]
    public void TheSongNeedsOneEpisode(int showing, double from, double to, bool found)
        => Assert.Equal(found, Found(Here, [Song(Opening, from, to)], Showing(showing, 4)).Count > 0);

    [Fact(DisplayName = "BR-CD-022: a film with the song over it is the theme before one that more episodes show, and a song of the ending tells nothing of an opening")]
    public void TheFilmWithTheSongComesFirst()
    {
        OtherEpisode[] others = [Another(1, (60, 90, 0), (150, 220, 20)), Another(2, (150, 220, 0)), Another(3, (150, 220, 0))];

        Assert.Equal(60, Assert.Single(Found(Here, [Song(Opening, 60, 90)], others)).Starts.TotalSeconds, 0.6);
        Assert.Equal(150, Assert.Single(Found(Here, [Song(Ending, 60, 90)], others)).Starts.TotalSeconds, 0.6);
    }

    [Theory(DisplayName = "BR-CD-023: a theme starts where its film does, or at its song's start within five seconds of that, and ends where the first of the two does, or at the song's end within five seconds after the film's")]
    [InlineData(60, 140, 60, 140)]
    [InlineData(64.5, 135.5, 60, 140)]
    [InlineData(66, 140, 66, 140)]
    [InlineData(60, 134, 60, 134)]
    [InlineData(30, 170, 30, 140)]
    public void ASongTellsTheEdgesOfItsFilm(double from, double to, double starts, double ends)
    {
        ThemePlace opening = Assert.Single(Found(Here, [Song(Opening, 60, 140)], Another(1, (from, to, 0))));

        Assert.Equal(starts, opening.Starts.TotalSeconds, 0.6);
        Assert.Equal(ends, opening.Ends.TotalSeconds, 0.6);
    }

    [Fact(DisplayName = "BR-CD-022: when the only episode compared shows two films near the same edge with other time between them, each longer than the title of a slot, as another cut of the same programme does, neither is a theme unless its song is known")]
    public void TwoFilmsInOneEpisodeDecideNothing()
    {
        AssertFound([], Another(1, (60, 90, 0), (150, 220, 20)));
        AssertFound([], Another(1, (60, 78, 0), (150, 220, 20)));
        AssertFound([(Opening, 150, 220)], Another(1, (60, 75, 0), (150, 220, 20)));
        AssertFound([(Opening, 60, 90)], Another(1, (60, 90, 0), (150, 220, 20)), Another(2, (60, 90, 0)));
        Assert.Equal(60, Assert.Single(Found(Here, [Song(Opening, 60, 90)], Another(1, (60, 90, 0), (150, 220, 20)))).Starts.TotalSeconds, 0.6);
    }

    [Theory(DisplayName = "BR-CD-022: when the only episode compared shows the same pictures for more than three minutes near the same edge, as another cut of the same programme does, no film beside them is a theme, unless its song is known")]
    [InlineData(239, 60d, 239d)]
    [InlineData(241, null, null)]
    public void PicturesAlikeForMoreThanThreeMinutesDecideNothing(double to, double? starts, double? ends)
    {
        OtherEpisode cut = Recorded(Long(1).ShowingAsHere(60, to).ShowingAsHere(330, 375), Starts, 1200);

        AssertTold(starts, ends, [], cut);
        AssertTold(330, 375, [], cut, Recorded(Long(2).ShowingAsHere(330, 375), Starts, 1200));
        AssertTold(330, 375, [Song(Opening, 330, 375)], cut);

        static void AssertTold(double? starts, double? ends, ThemePlace[] songs, params OtherEpisode[] others)
        {
            SegmentEvidence evidence = Long(0).Evidence();
            ThemePlace? opening = ThemesByFilm.Find(evidence, others, songs, Surroundings(evidence, Context(starts: Starts, ends: 1200))).SingleOrDefault();

            Assert.Equal((starts, ends), (Rounded(opening?.Starts), Rounded(opening?.Ends)));
        }

        static double? Rounded(TimeSpan? at) => at is { } told ? Math.Round(told.TotalSeconds) : null;

        static SyntheticReadings Long(int film) => new SyntheticReadings(1210, framesASecond: FramesASecond).Showing(0, 1210, film);
    }

    [Fact(DisplayName = "BR-CD-022: a film near the other edge leaves the theme of a short programme decided, however long it is")]
    public void AFilmAtTheOtherEdgeLeavesTheThemeDecided()
    {
        AssertFound([(Opening, 60, 110), (Ending, 400, 460)], Another(1, (60, 110, 0), (400, 460, 40)));
        AssertFound([(Ending, 500, 560)], Another(1, (60, 245, 0), (500, 560, 0)));
    }

    [Fact(DisplayName = "BR-CD-022: a theme reaches as far as half of the episodes that show its film show the same pictures")]
    public void TheThemeReachesAsFarAsHalfOfThemShowIt()
    {
        AssertFound([(Opening, 50, 120)], Another(1, (50, 100, 0)), Another(2, (60, 120, 0)));
        AssertFound([(Opening, 60, 110)], Another(1, (50, 100, 0)), Another(2, (60, 120, 0)), Another(3, (70, 110, 0)), Another(4, (75, 105, 0)));
        AssertFound([(Opening, 60, 110)], Another(1, (50, 100, 0)), Another(2, (60, 120, 0)), Another(3, (70, 110, 0)));
        AssertFound([(Opening, 60, 110)], Another(1, (50, 100, 0)), Another(2, (60, 120, 0)), Another(3, (70, 110, 0)), Another(4));
    }

    [Fact(DisplayName = "BR-CD-022: of two films near the start, the one more episodes show is the opening, and of two as many show the longer")]
    public void TheFilmMoreEpisodesShowIsTheOpening()
    {
        AssertFound([(Opening, 60, 90)], Another(1, (60, 90, 0)), Another(2, (60, 90, 0)), Another(3, (150, 220, 0)));
        AssertFound([(Opening, 150, 220)], Another(1, (60, 90, 0), (150, 220, 20)), Another(2, (60, 90, 0), (150, 220, 20)));
    }

    [Theory(DisplayName = "BR-CD-022: a theme lasts 20 seconds or more, and no longer than a quarter of the programme or three minutes")]
    [InlineData(60, 80.4, true)]
    [InlineData(60, 78, false)]
    [InlineData(60, 204, true)]
    [InlineData(60, 206, false)]
    public void AThemeLastsAsLongAsOne(double from, double to, bool found)
        => AssertFound(found ? [(Opening, from, to)] : [], Another(1, (from, to, 0)));

    [Theory(DisplayName = "BR-CD-022: in a longer programme a theme lasts no more than three minutes, with the sponsors at the film's end and with what its song adds counted too")]
    [InlineData(239, 229d, null, true)]
    [InlineData(241, 231d, null, false)]
    [InlineData(244, 234d, null, false)]
    [InlineData(236, null, 239d, true)]
    [InlineData(236, null, 241d, false)]
    public void AThemeLastsThreeMinutesAtMost(double to, double? sponsoredFrom, double? songEnds, bool found)
    {
        SyntheticReadings here = Long(0);
        SegmentEvidence evidence = (sponsoredFrom is { } from ? here.Sponsored(from) : here).Evidence();
        ThemePlace[] songs = songEnds is { } ends ? [Song(Opening, 70, ends)] : [];

        OtherEpisode[] others = [.. new[] { 1, 2 }.Select(film => Recorded(Long(film).ShowingAsHere(60, to), Starts, 790))];

        Assert.Equal(found, ThemesByFilm.Find(evidence, others, songs, Surroundings(evidence, Context(starts: Starts, ends: 790))).Count > 0);

        static SyntheticReadings Long(int film) => new SyntheticReadings(800, framesASecond: FramesASecond).Showing(0, 800, film);
    }

    [Fact(DisplayName = "BR-CD-022: the sponsors' pictures at the end of the film stay the programme, and the place keeps where the film ended with them")]
    public void TheSponsorsStayTheProgramme()
    {
        SyntheticReadings here = Here.Sponsored(110);
        ThemePlace opening = Assert.Single(Found(here, Another(1, (60, 120, 0))));

        Assert.Equal((60, 110, 120), (Math.Round(opening.Starts.TotalSeconds), Math.Round(opening.Ends.TotalSeconds), Math.Round(opening.SlotEnds.TotalSeconds)));
    }

    [Theory(DisplayName = "BR-CD-022: what every episode shows as the programme starts, before the theme, as the title of its slot and the sponsors, stays the programme up to the change of the picture in a quiet 5, 10 or 15 seconds after the programme's start, give or take a quarter of a second")]
    [InlineData(17, 17)]
    [InlineData(22, 22)]
    [InlineData(27, 27)]
    [InlineData(21.8, 21.8)]
    [InlineData(22.2, 22.2)]
    [InlineData(21.6, 12)]
    [InlineData(22.4, 12)]
    [InlineData(19.7, 12)]
    [InlineData(32, 12)]
    public void WhatStartsTheProgrammeStaysTheProgramme(double at, double starts) => AssertStarts(starts, Starting.Seen(at), (12, 62, 0));

    [Fact(DisplayName = "BR-CD-022: without a silence that tells where the programme starts, the theme stays as it is")]
    public void WithoutTheProgrammesStartTheThemeStaysAsItIs() => AssertStarts(12, Here.Seen(22), (12, 62, 0));

    [Theory(DisplayName = "BR-CD-022: such a quiet before the theme's film, or in a theme that lies further in, leaves the theme as it is")]
    [InlineData(22)]
    [InlineData(70)]
    public void AThemeFurtherInStaysAsItIs(double at) => AssertStarts(60, Starting.Seen(at), (60, 110, 0));

    [Theory(DisplayName = "BR-CD-022: the quiet before the theme lasts 0.3 to 5 seconds at -50 dBFS or less, and the picture changes in it by 20 or more")]
    [InlineData(0.4, 100, 20, true)]
    [InlineData(0.24, 100, 20, false)]
    [InlineData(4.8, 100, 20, true)]
    [InlineData(5.4, 100, 20, false)]
    [InlineData(0.4, 99, 20, false)]
    [InlineData(0.4, 100, 19, false)]
    public void SoundAndPictureChangeTogetherBeforeTheTheme(double lasting, byte level, int change, bool parted)
        => AssertStarts(parted ? 22 : 12, Starting.QuietAround(22, lasting, level).Cut(22, (change - 0.5) / 255), (12, 62, 0));

    [Fact(DisplayName = "BR-CD-022: a change of the picture without a quiet, and a quiet without a change of the picture, leave the theme as it is")]
    public void OneOfTheTwoLeavesTheThemeAsItIs()
    {
        AssertStarts(12, Starting.Cut(22, 0.9), (12, 62, 0));
        AssertStarts(12, Starting.QuietAround(22, 1, SyntheticReadings.Hushed), (12, 62, 0));
    }

    [Theory(DisplayName = "BR-CD-022: the sponsors' pictures in a row after the title of the slot stay the programme all together, quiet or not, when one of them changes 5, 10 or 15 seconds after the programme's start")]
    [InlineData(17, 27)]
    [InlineData(22, 32)]
    [InlineData(27, 37)]
    [InlineData(32, 12)]
    [InlineData(19.5, 12)]
    public void TheSponsorsAfterTheTitleStayTheProgramme(double from, double starts)
    {
        AssertStarts(starts, Starting.Sponsored(from), (12, 80, 0));
        AssertStarts(starts, Starting.Seen(from).Sponsored(from), (12, 80, 0));
    }

    [Fact(DisplayName = "BR-CD-022: of several such places the theme starts at the last one, and a film too short from there on is no theme")]
    public void TheThemeStartsAtTheLastQuiet()
    {
        AssertStarts(22, Starting.Seen(17, 22), (12, 62, 0));
        AssertStarts(22, Starting.Seen(22), (12, 44, 0));
        Assert.Empty(Found(Starting.Seen(22), Another(1, (12, 40, 0))));
    }

    [Fact(DisplayName = "BR-CD-022: a film too short without what starts the programme does not keep one that fewer episodes show from being the theme, and one too long does")]
    public void AFilmThatIsMostlyTheTitleLeavesTheThemeDecided()
    {
        ThemePlace opening = Assert.Single(Found(Starting.Seen(22), Another(1, (12, 38, 0), (60, 110, 45)), Another(2, (12, 38, 0), (60, 110, 45)), Another(3, (12, 38, 0))));

        Assert.Equal(60, opening.Starts.TotalSeconds, 0.6);
        Assert.Equal(110, opening.Ends.TotalSeconds, 0.6);
        AssertFound([], Another(1, (12, 162, 0), (200, 250, 45)), Another(2, (12, 162, 0), (200, 250, 45)), Another(3, (12, 162, 0)));
    }

    [Theory(DisplayName = "BR-CD-022: an ending without a known song lasts 40 seconds or more without its sponsors")]
    [InlineData(492, true)]
    [InlineData(498, false)]
    public void AnEndingLastsAsLongAsOneWithoutItsSponsors(double from, bool found)
    {
        IReadOnlyList<ThemePlace> themes = Found(Here.Sponsored(535), Another(1, (from, 545, 0)));

        Assert.Equal(found ? [(Ending, 535)] : [], themes.Select(theme => (theme.Kind, Math.Round(theme.Ends.TotalSeconds))));
    }

    [Fact(DisplayName = "BR-CD-022: what starts the programme stays the programme also when the sound known to be the theme's song starts with it")]
    public void ASongFromTheProgrammesStartLeavesWhatStartsIt()
        => Assert.Equal(17, Assert.Single(Found(Starting.Seen(17), [Song(Opening, 12, 62)], Another(1, (12, 62, 0)))).Starts.TotalSeconds, 0.1);

    [Fact(DisplayName = "BR-CD-022: a recording of the same story is no episode to compare with, so what it alone shows is no theme, and it is not counted among the episodes")]
    public void TheSameStoryIsNoEpisode()
    {
        OtherEpisode again = Recorded(Here.Showing(0, Starts, 9), Starts, Ends);

        AssertFound([], again);
        AssertFound([(Opening, 60, 110)], again, Another(1, (60, 110, 0)));
        AssertFound([], again, Another(1, (60, 110, 0)), Another(2));
    }

    [Fact(DisplayName = "BR-CD-022: nothing is found without readings, episodes or what lies around")]
    public void NothingIsFoundWithoutWhatItReads()
    {
        SegmentEvidence evidence = Here.Evidence();
        ThemeSurroundings around = Surroundings(evidence, Context(starts: Starts, ends: Ends));

        Assert.Throws<ArgumentNullException>(() => ThemesByFilm.Find(null!, [], [], around));
        Assert.Throws<ArgumentNullException>(() => ThemesByFilm.Find(evidence, null!, [], around));
        Assert.Throws<ArgumentNullException>(() => ThemesByFilm.Find(evidence, [], null!, around));
        Assert.Throws<ArgumentNullException>(() => ThemesByFilm.Find(evidence, [], [], null!));
    }

    [Fact(DisplayName = "BR-CD-022: recordings of one other story are one episode, told by the longest of them")]
    public void AStoryRecordedTwiceIsOneEpisode()
    {
        OtherEpisode once = Another(1, (60, 110, 0), (500, 560, 0));
        OtherEpisode cut = Kept(once, 0, 400);

        AssertFound([], once, once, Another(2));
        AssertFound([(Opening, 60, 110), (Ending, 500, 560)], cut, once);
        AssertFound([(Opening, 60, 110), (Ending, 500, 560)], once, cut);
        AssertFound([(Opening, 60, 110), (Ending, 500, 560)], once, once, Another(2, (60, 110, 0), (500, 560, 0)), Another(3));
    }

    [Theory(DisplayName = "BR-CD-022: in a programme of five minutes too, a film that one of two episodes shows is no theme")]
    [InlineData(1, true)]
    [InlineData(2, false)]
    public void AShortProgrammeCountsItsEpisodesAlike(int compared, bool found)
    {
        OtherEpisode[] others = [Recorded(Short(1).ShowingAsHere(60, 100), Starts, 305), Recorded(Short(2), Starts, 305)];
        SegmentEvidence evidence = Short(0).Evidence();

        Assert.Equal(found, ThemesByFilm.Find(evidence, others[..compared], [], Surroundings(evidence, Context(starts: Starts, ends: 305))).Count > 0);

        static SyntheticReadings Short(int film) => new SyntheticReadings(310, framesASecond: FramesASecond).Showing(0, 310, film);
    }

    [Theory(DisplayName = "BR-CD-022: a short title is no theme by the pictures standing still after it, as those of somebody who speaks")]
    [InlineData(74, false)]
    [InlineData(76, true)]
    public void AShortTitleBeforeStillPicturesIsNoTheme(double until, bool found)
        => Assert.Equal(found, Found(Here.Lit(until, 120, _ => 90), Recorded(Here.Showing(0, Minutes, 1).ShowingAsHere(60, until).Lit(until, 120, _ => 90), Starts, Ends)).Count > 0);

    [Fact(DisplayName = "BR-CD-022: the next episode's preview after the ending stays the programme, though every episode shows the same announcement after it")]
    public void ThePreviewAfterTheEndingStaysTheProgramme()
        => AssertFound([(Ending, 480, 540)], Another(1, (480, 540, 0), (555, 585, 0)), Another(2, (480, 540, 0), (555, 585, 0)));

    [Fact(DisplayName = "BR-CD-022: an ending whose pictures mostly stand still is found beside the programme's own announcement of livelier ones")]
    public void ACalmEndingIsFoundBesideTheAnnouncement()
    {
        ThemePlace ending = Assert.Single(Found(Calm(Here), Recorded(Calm(Here.Showing(0, Minutes, 1).ShowingAsHere(480, 540).ShowingAsHere(555, 585)), Starts, Ends)));

        Assert.Equal((Ending, 480d, 540d), (ending.Kind, Math.Round(ending.Starts.TotalSeconds), Math.Round(ending.Ends.TotalSeconds)));

        static SyntheticReadings Calm(SyntheticReadings readings) => Enumerable.Range(0, 5).Aggregate(readings, (calm, at) => calm.Lit(482 + (12 * at), 490 + (12 * at), _ => 90));
    }

    [Fact(DisplayName = "BR-CD-022: a programme of six minutes beside a longer one, as that shown before it to announce it, is no episode without the theme, and a film it alone shows is none")]
    public void AnAnnouncingProgrammeTellsNothingAlone()
    {
        AssertFound([(Opening, 60, 110)], Another(1, (60, 110, 0)), Lasting(6));
        AssertFound([], Another(1, (60, 110, 0)), Lasting(6.5));
        AssertFound([(Opening, 60, 110)], Lasting(6.5, (60, 110)));
        AssertFound([], Lasting(6, (60, 110)));
        AssertFound([], Lasting(6, (60, 110)), Lasting(5));
        AssertFound([(Opening, 60, 110)], Lasting(6, (60, 110)), Another(1, (60, 110, 0)));

        static OtherEpisode Lasting(double minutes, params (double From, double To)[] shown)
            => Recorded(shown.Aggregate(new SyntheticReadings(450, framesASecond: FramesASecond).Showing(0, 450, (int)minutes), (readings, part) => readings.ShowingAsHere(part.From, part.To)), Starts, Starts + (60 * minutes));
    }

    [Fact(DisplayName = "BR-CD-022: beside a programme of five minutes a longer one is no episode without the theme either, and a film it alone shows is none")]
    public void ALongerProgrammeTellsAShortOneNothingAlone()
    {
        AssertDecided(true, Short(1).ShowingAsHere(60, 100), Another(2));
        AssertDecided(false, Short(1), Another(2, (60, 100, 0)));
        AssertDecided(true, Short(1).ShowingAsHere(60, 100), Another(2, (60, 100, 0)));
        AssertDecided(false, null, Another(2, (60, 100, 0)));

        static void AssertDecided(bool decided, SyntheticReadings? shortOne, OtherEpisode longer)
        {
            SegmentEvidence evidence = Short(0).Evidence();
            OtherEpisode[] others = shortOne is null ? [longer] : [Recorded(shortOne, Starts, 305), longer];

            Assert.Equal(decided, ThemesByFilm.Find(evidence, others, [], Surroundings(evidence, Context(starts: Starts, ends: 305))).Count > 0);
        }

        static SyntheticReadings Short(int film) => new SyntheticReadings(310, framesASecond: FramesASecond).Showing(0, 310, film);
    }

    [Fact(DisplayName = "BR-CD-030: a theme found by its film stays whole and tells where this episode's own voice is in it, compared with the episodes that show the film alone")]
    public void AThemeTellsTheVoiceInIt()
    {
        SyntheticReadings here = Here.Talking(62, 77, 20);

        Assert.Equal([(60d, 110d, 62d, 77d)], Told(Another(1, (60, 110, 45))));
        Assert.Equal([(60d, 110d, 62d, 77d)], Told(Another(1, (60, 110, 45)), Another(2, (60, 110, 0)), Recorded(Here.Showing(0, Minutes, 3).Talking(62, 77, 20), Starts, Ends)));
        Assert.Empty(Assert.Single(Found(Here, Another(1, (60, 110, 45)))).Voices);

        (double, double, double, double)[] Told(params OtherEpisode[] others)
            => [.. Found(here, others).SelectMany(theme => theme.Voices.Select(voice => (Math.Round(theme.Starts.TotalSeconds), Math.Round(theme.Ends.TotalSeconds), Math.Round(voice.Starts.TotalSeconds), Math.Round(voice.Ends.TotalSeconds))))];
    }

    private static OtherEpisode Kept(OtherEpisode episode, double from, double to)
        => episode with { Frames = episode.Frames.ToArray().Where(frame => frame.At >= TimeSpan.FromSeconds(from) && frame.At <= TimeSpan.FromSeconds(to)).ToArray() };

    private static OtherEpisode Another(int film, params (double From, double To, double Later)[] shown)
        => Recorded(shown.Aggregate(Here.Showing(0, Minutes, film), (readings, part) => readings.ShowingAsHere(part.From, part.To, part.Later)), Starts, Ends);

    private static OtherEpisode[] Showing(int showing, int compared)
        => [.. Enumerable.Range(1, compared).Select(film => film <= showing ? Another(film, (60, 110, 0)) : Another(film))];

    private static ThemePlace Song(SegmentKind kind, double from, double to) => new(kind, TimeSpan.FromSeconds(from), TimeSpan.FromSeconds(to));

    private static IReadOnlyList<ThemePlace> Found(SyntheticReadings here, params OtherEpisode[] others) => Found(here, [], others);

    private static IReadOnlyList<ThemePlace> Found(SyntheticReadings here, ThemePlace[] songs, params OtherEpisode[] others)
    {
        SegmentEvidence evidence = here.Evidence();

        return ThemesByFilm.Find(evidence, others, songs, Surroundings(evidence, Context(starts: Starts, ends: Ends)));
    }

    private static void AssertStarts(double starts, SyntheticReadings here, (double From, double To, double Later) film)
    {
        ThemePlace opening = Assert.Single(Found(here, Another(1, film)));

        Assert.Equal(starts, opening.Starts.TotalSeconds, 0.6);
        Assert.Equal(film.To, opening.Ends.TotalSeconds, 0.6);
    }

    private static void AssertFound((SegmentKind Kind, double Starts, double Ends)[] told, params OtherEpisode[] others)
    {
        IReadOnlyList<ThemePlace> found = Found(Here, others);

        Assert.Equal(told.Select(theme => theme.Kind), found.Select(theme => theme.Kind));
        Assert.All(told.Zip(found), theme => Assert.Equal(theme.First.Starts, theme.Second.Starts.TotalSeconds, 0.6));
        Assert.All(told.Zip(found), theme => Assert.Equal(theme.First.Ends, theme.Second.Ends.TotalSeconds, 0.6));
    }
}
