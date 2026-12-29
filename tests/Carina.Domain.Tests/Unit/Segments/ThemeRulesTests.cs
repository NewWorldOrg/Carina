using Carina.Domain.Programmes;
using Carina.Domain.Segments;

using static Carina.Domain.Tests.Unit.Segments.CaptionScenes;
using static Carina.Domain.Tests.Unit.Segments.ThemeScenes;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class ThemeRulesTests
{
    private const SegmentKind Opening = SegmentKind.Opening;

    private const SegmentKind Ending = SegmentKind.Ending;

    [Theory(DisplayName = "BR-CD-021: ninety seconds between two silences are an opening in anime and in a programme of no known genre alone")]
    [InlineData(7, 0, true)]
    [InlineData(6, 2, true)]
    [InlineData(null, 0, true)]
    [InlineData(6, 0, false)]
    [InlineData(3, 0, false)]
    public void NinetySecondsAreAnOpeningInAnime(int? genre, int sort, bool found)
        => Assert.Equal(found ? [(Opening, 60d, 150d)] : [], Decided(Readings.Seen(60, 150), Context(genres: genre is int kind ? [new ProgrammeGenre(kind, sort)] : [])));

    [Theory(DisplayName = "BR-CD-022: the film another episode shows too is an opening or an ending in a programme of any genre")]
    [InlineData(0)]
    [InlineData(3)]
    [InlineData(5)]
    [InlineData(7)]
    [InlineData(8)]
    public void TheSameFilmIsAThemeInAnyGenre(int genre)
        => AssertDecided([(Opening, 60, 100), (Ending, 1600, 1650)], Decided(Readings, Context(genres: [new ProgrammeGenre(genre, 0)]).ShownElsewhere((60, 100), (1600, 1650))));

    [Fact(DisplayName = "BR-CD-022: a song played over other pictures than in every other episode, as over the last scene of a drama, is no theme")]
    public void ASongOverOtherPicturesIsNoTheme()
    {
        SegmentContext context = Context([Song(60, 140), Song(1600, 1680, Ending)]);

        Assert.Equal([(Opening, 60d, 140d)], Decided(Readings, context.ShownElsewhere((60, 140))));
        Assert.Empty(Decided(Readings, context.ShownElsewhere()));
        Assert.Empty(Decided(Readings, context));
    }

    [Fact(DisplayName = "BR-CD-022, BR-CD-023: a song known to play over other pictures keeps ninety seconds elsewhere from being taken")]
    public void ASongOverOtherPicturesLeavesNoOtherPlace()
        => Assert.Empty(Decided(Readings.Seen(60, 150), Context([Song(220, 300)]).ShownElsewhere()));

    [Fact(DisplayName = "BR-CD-022, BR-CD-021: ninety seconds between two silences are an opening of an anime whatever pictures the other episodes show there")]
    public void NinetySecondsNeedNoOtherEpisode()
        => Assert.Equal([(Opening, 60d, 150d)], Decided(Readings.Seen(60, 150), Context([Song(62, 144)]).ShownElsewhere()));

    [Theory(DisplayName = "BR-CD-023: the film is told by its song's edges, which lie in silences, within five seconds of its own, by its own when the song reaches further, as over the last scene of a drama, and by the song's end when the film goes on after it, as over the sponsors")]
    [InlineData(60, 140, 60, 140)]
    [InlineData(64.5, 135.5, 60, 140)]
    [InlineData(66, 140, 66, 140)]
    [InlineData(60, 134, 60, 134)]
    [InlineData(20, 144, 20, 140)]
    [InlineData(60, 160, 60, 140)]
    public void TheSongTellsTheEdgesOfItsFilm(double from, double to, double starts, double ends)
        => AssertDecided([(Opening, starts, ends)], Decided(Readings, Context([Song(60, 140)]).ShownElsewhere((from, to))));

    [Fact(DisplayName = "BR-CD-023: ninety seconds between two silences are taken for the film they hold most of, before the film itself and before any other ninety seconds")]
    public void NinetySecondsAroundTheFilmAreTaken()
    {
        Assert.Equal([(Opening, 200d, 290d)], Decided(Readings.Seen(60, 150, 200, 290), Context().ShownElsewhere((210, 280))));
        AssertDecided([(Opening, 300, 340)], Decided(Readings.Seen(60, 150), Context().ShownElsewhere((300, 340))));
    }

    [Fact(DisplayName = "BR-CD-023: a film shorter than a song, as a prologue told alike in every episode, does not take the place of the only ninety seconds between two digital silences")]
    public void APrologueLeavesTheNinetySecondsTheirPlace()
    {
        SyntheticReadings silent = Readings.Silent(60, 150);

        Assert.Equal([(Opening, 60d, 150d)], Decided(silent, Context().ShownElsewhere((20, 45))));
        Assert.Equal([(Opening, 60d, 150d)], Decided(silent, Context().ShownElsewhere((300, 358))));
        AssertDecided([(Opening, 300, 360)], Decided(silent, Context().ShownElsewhere((300, 360))));
        AssertDecided([(Opening, 300, 340)], Decided(silent, Context([Song(290, 350)]).ShownElsewhere((300, 340))));
        AssertDecided([(Opening, 300, 340)], Decided(Readings.Silent(60, 150, 200, 290), Context().ShownElsewhere((300, 340))));
    }

    [Theory(DisplayName = "BR-CD-021: of two places for an opening more than a second apart at either edge neither is taken, and of two within a second the one measured by the picture is")]
    [InlineData(60.9, 150.9, true)]
    [InlineData(61, 151, true)]
    [InlineData(61.1, 151.1, false)]
    [InlineData(200, 290, false)]
    public void TwoPlacesDecideNothing(double starts, double ends, bool found)
        => Assert.Equal(found ? [(Opening, 60d, 150d)] : [], Decided(Readings.Seen(60, 150, starts, ends)));

    [Fact(DisplayName = "BR-CD-021: two places are compared by the ends they have before the sponsors' screen is taken off: one place told once with the screen and once without it is one, and two places that only end alike without it are two")]
    public void TwoPlacesAreComparedWithTheirSponsors()
    {
        Assert.Equal([(Opening, 100d, 180.2)], Decided(Readings.Seen(100, 100.9, 190, 190.9).Silent(180.2)));
        Assert.Empty(Decided(Readings.Seen(100, 100.9, 189.9, 191).Silent(185, 185.7)));
    }

    [Theory(DisplayName = "BR-CD-021: of several places for an opening, the one with a digital silence at both edges is taken when it is the only one")]
    [InlineData(new double[0], null)]
    [InlineData(new[] { 60d, 150 }, 60d)]
    [InlineData(new[] { 200d, 290 }, 200d)]
    [InlineData(new[] { 60d, 150, 200 }, 60d)]
    [InlineData(new[] { 60d, 150, 290 }, 60d)]
    [InlineData(new[] { 60d, 290 }, null)]
    [InlineData(new[] { 60d, 150, 200, 290 }, null)]
    public void ThePlaceBetweenTwoDigitalSilencesIsTaken(double[] silences, double? starts)
        => Assert.Equal(starts is { } at ? [(Opening, at, at + 90)] : [], Decided(Readings.Seen(60, 150, 200, 290).Silent(silences)));

    [Theory(DisplayName = "BR-CD-021: an edge is at a digital silence when it lies in it or no further than 0.05 of a second beside it")]
    [InlineData(59.6, 60, true)]
    [InlineData(59.46, 59.96, true)]
    [InlineData(59.44, 59.94, false)]
    [InlineData(60.04, 61.04, true)]
    [InlineData(60.06, 61.06, false)]
    public void AnEdgeIsAtTheDigitalSilenceBesideIt(double from, double to, bool found)
        => Assert.Equal(found ? [(Opening, 60d, 150d)] : [], Decided(Readings.Seen(60, 150, 200, 290).Quiet(from, to).Silent(150)));

    [Fact(DisplayName = "BR-CD-021: the end of a place is compared with the silences before the sponsors' screen is taken off")]
    public void TheEndBeforeTheSponsorsAreTakenOffIsAtTheSilence()
    {
        Assert.Equal([(Opening, 60d, 140d)], Decided(Readings.Seen(60, 150, 200, 290).Silent(60, 140, 150)));
        Assert.Empty(Decided(Readings.Seen(60, 150, 200, 290).Silent(60, 140)));
    }

    [Fact(DisplayName = "BR-CD-021: of places a second apart at most, all between two digital silences, the first is taken, as it is when they are the only ones")]
    public void OfOnePlaceMeasuredTwiceTheFirstIsTaken()
        => Assert.Equal([(Opening, 60d, 150d)], Decided(Readings.Seen(60, 150, 60.9, 150.95, 200, 290).Silent(60, 150, 60.9, 150.95)));

    [Fact(DisplayName = "BR-CD-021: a place between two digital silences is told by the picture's edges when the picture measured the same place, though the picture changes beside the silence")]
    public void ThePlaceTakenIsToldByThePicture()
        => Assert.Equal([(Opening, 60d, 150d)], Decided(Readings.Seen(60, 150, 200, 290).Quiet(60.08, 60.62).Quiet(149.45, 150.41)));

    [Fact(DisplayName = "BR-CD-021: of two places for an ending, the one with a digital silence at both edges is taken too")]
    public void TheEndingBetweenTwoDigitalSilencesIsTaken()
        => Assert.Equal([(Ending, 1480d, 1570d)], Decided(Readings.Seen(1480, 1570, 1600, 1690).Silent(1480, 1570, 1600)));

    [Fact(DisplayName = "BR-CD-023: the place that holds the song is taken before the one between two digital silences")]
    public void TheSongComesBeforeTheSilences()
        => Assert.Equal([(Opening, 200d, 290d)], Decided(Readings.Seen(60, 150, 200, 290).Silent(60, 150), Song(202, 284)));

    [Fact(DisplayName = "BR-CD-023: two places that each hold a song are left undecided, whatever silences lie around them")]
    public void TheSilencesDecideNothingBetweenTwoSongs()
        => Assert.Empty(Decided(Readings.Seen(60, 150, 200, 290).Silent(60, 150), Song(62, 144), Song(202, 284)));

    [Fact(DisplayName = "BR-CD-021: a song of the ending keeps no opening from being taken by its silences")]
    public void TheEndingsSongLeavesTheOpeningToTheSilences()
        => Assert.Equal([(Opening, 60d, 150d), (Ending, 1600d, 1690d)], Decided(Readings.Seen(60, 150, 200, 290, 1600, 1690).Silent(60, 150), Song(1602, 1684, Ending)));

    [Theory(DisplayName = "BR-CD-021: where a known song of the kind is heard only in parts, a place is taken by its silences only when it holds more than half of one part, and a call of 12 seconds is no part")]
    [InlineData(new[] { 202d, 240, 242, 284 }, false)]
    [InlineData(new[] { 62d, 100, 102, 144 }, true)]
    [InlineData(new[] { 202d, 252 }, false)]
    [InlineData(new[] { 131d, 170 }, false)]
    [InlineData(new[] { 130d, 169 }, true)]
    [InlineData(new[] { 202d, 240, 62, 100 }, true)]
    [InlineData(new[] { 202d, 214 }, true)]
    public void ThePartsOfASongTellWhereTheSilencesMayChoose(double[] parts, bool found)
        => Assert.Equal(found ? [(Opening, 60d, 150d)] : [], Decided(Readings.Seen(60, 150, 200, 290).Silent(60, 150), [.. parts.Chunk(2).Select(part => Song(part[0], part[1]))]));

    [Fact(DisplayName = "BR-CD-021: the parts of a song keep the only place for an opening from nothing")]
    public void ThePartsOfASongLeaveTheOnlyPlaceAlone()
        => Assert.Equal([(Opening, 60d, 150d)], Decided(Readings.Seen(60, 150), Song(202, 240), Song(242, 284)));

    [Fact(DisplayName = "BR-CD-021: of three places for an opening none is taken when any two of them are more than a second apart, though the first is within a second of both others")]
    public void ThreePlacesAreOneWhenEveryTwoAre()
    {
        SyntheticReadings readings = Readings.Seen(60, 150).QuietAround(59.1, 0.4).QuietAround(149.1, 0.4);

        Assert.Equal([(Opening, 60d, 150d)], Decided(readings));
        Assert.Empty(Decided(readings.QuietAround(60.9, 0.4).QuietAround(150.9, 0.4)));
    }

    [Theory(DisplayName = "BR-CD-021: an opening after a long digital silence starts where the picture changes, and the middle of that silence is not a second place for it")]
    [InlineData(1.8)]
    [InlineData(2.6)]
    [InlineData(5)]
    public void ALongSilenceIsNoSecondPlace(double lasting)
        => Assert.Equal([(Opening, 60d, 150d)], Decided(Readings.Quiet(60 - lasting, 60).Cut(60, 0.9).QuietAround(150, 0.4).Cut(150, 0.9)));

    [Fact(DisplayName = "BR-CD-023: two places for an opening leave the ending, which has one, decided")]
    public void TwoPlacesForOneLeaveTheOther()
        => Assert.Equal([(Ending, 1600d, 1690d)], Decided(Readings.Seen(60, 150, 200, 290, 1600, 1690)));

    [Fact(DisplayName = "BR-CD-023: of several places of 90 seconds, the one that holds more than half of the song is taken")]
    public void TheSongTellsThePlacesApart()
    {
        Assert.Equal([(Opening, 200d, 290d)], Decided(Readings.Seen(60, 150, 200, 290), Song(202, 284)));
        Assert.Equal([(Ending, 1600d, 1690d)], Decided(Readings.Seen(1480, 1570, 1600, 1690), Song(1602, 1684, Ending)));
    }

    [Theory(DisplayName = "BR-CD-023: a place of 90 seconds is taken for the song's only when it holds more than half of the song")]
    [InlineData(219.9, true)]
    [InlineData(220, false)]
    public void ThePlaceHoldsMostOfTheSong(double songEnds, bool taken)
        => Assert.Equal(taken ? [(Opening, 60d, 150d)] : [], Decided(Readings.Seen(60, 150), Song(80, songEnds)));

    [Fact(DisplayName = "BR-CD-023: with no place of 90 seconds at the song, or several, the song's own place is taken")]
    public void TheSongAloneIsATheme()
    {
        Assert.Equal([(Opening, 60d, 140d)], Decided(Readings, Context([Song(60, 140)]).ShownElsewhere((57, 143))));
        Assert.Equal([(Opening, 220d, 300d)], Decided(Readings.Seen(60, 150), Context([Song(220, 300)]).ShownElsewhere((217, 303))));
        Assert.Equal([(Opening, 230d, 300d)], Decided(Readings.Seen(210, 215, 300, 305), Context([Song(230, 300)]).ShownElsewhere((227, 303))));
        Assert.Equal([(Ending, 1600d, 1680d)], Decided(Readings, Context([Song(1600, 1680, Ending)]).ShownElsewhere((1597, 1683))));
    }

    [Fact(DisplayName = "BR-CD-023: of two songs neither is taken, unless one place of 90 seconds holds one of them, or another episode shows the film of one")]
    public void TwoSongsDecideNothing()
    {
        Assert.Equal([(Opening, 200d, 270d)], Decided(Readings, Context([Song(40, 110), Song(200, 270)]).ShownElsewhere((197, 273))));
        Assert.Empty(Decided(Readings, Song(40, 110), Song(200, 270)));
        Assert.Empty(Decided(Readings.Seen(300, 390), Song(40, 110), Song(200, 270)));
        Assert.Equal([(Opening, 195d, 285d)], Decided(Readings.Seen(195, 285), Song(40, 110), Song(200, 270)));
    }

    [Fact(DisplayName = "BR-CD-023: an ending that starts before the opening ends takes both away")]
    public void AnEndingBeforeTheOpeningEndsTakesBothAway()
    {
        SegmentContext minutes = Context(starts: 0, ends: 300);

        Assert.Empty(Decided(Readings.Seen(70, 160, 145, 235), minutes));
        Assert.Equal([(Opening, 50d, 140d), (Ending, 145d, 235d)], Decided(Readings.Seen(50, 140, 145, 235), minutes));
        Assert.Equal([(Opening, 50d, 140d), (Ending, 140d, 230d)], Decided(Readings.Seen(50, 140, 230), minutes));
    }

    [Theory(DisplayName = "BR-CD-023: an edge within a second of an advert's edge is that edge")]
    [InlineData(151, 150)]
    [InlineData(150.3, 150)]
    [InlineData(149, 150)]
    [InlineData(148.95, 148.95)]
    public void AThemeEndsWhereTheAdvertsStart(double ends, double decided)
        => Assert.Equal([(Opening, Math.Round(ends - 90, 2), decided)], Decided(Readings.Silent(165, 180).Seen(ends - 90, ends).QuietAround(150, 0.4)));

    [Fact(DisplayName = "BR-CD-023: an ending's edges are those of the adverts beside it too")]
    public void AnEndingEndsWhereTheAdvertsStart()
        => Assert.Equal([(Ending, 1600d, 1690.8)], Decided(Readings.Seen(1600, 1690).Silent(1690.8, 1705.8, 1720.8)));

    [Theory(DisplayName = "BR-CD-023: a theme that starts within a second of an advert's end starts at that end")]
    [InlineData(61, 61)]
    [InlineData(59, 59)]
    [InlineData(58.9, 60)]
    public void AThemeStartsWhereTheAdvertsEnd(double adverts, double decided)
        => Assert.Equal([(Opening, decided, 150d)], Decided(Readings.Silent(adverts - 30, adverts - 15, adverts).Seen(60, 150)));

    [Theory(DisplayName = "BR-CD-023: a theme's edge in the same digital silence as an advert's edge is that edge, however long the silence is")]
    [InlineData(57.6, 60, 58.8)]
    [InlineData(60, 62.4, 61.2)]
    [InlineData(57.5, 59.9, 60)]
    public void AThemeStartsInTheSilenceTheAdvertsEndIn(double from, double to, double decided)
    {
        double middle = (from + to) / 2;

        Assert.Equal([(Opening, decided, 150d)], Decided(Readings.Seen(60, 150).Quiet(from, to).Silent(middle - 30, middle - 15)));
        Assert.Equal([(Opening, 60d, 210 - decided)], Decided(Readings.Seen(60, 150).Quiet(210 - to, 210 - from).Silent(210 - middle + 15, 210 - middle + 30)));
    }

    [Fact(DisplayName = "BR-CD-021, BR-CD-014: an opening stays one when the advert before it is found by the changes of the picture, though the silence between them reaches far into the opening")]
    public void AnOpeningBesideAnAdvertFoundByThePictureStays()
        => Assert.Equal([(Opening, 61.15, 150d)], Decided(Readings.Seen(60, 150).Quiet(59.9, 62.4).Silent(30, 45).Cut(45, 0.9)));

    [Theory(DisplayName = "BR-CD-023: an opening that starts within a second of the programme's start starts there")]
    [InlineData(61, 61)]
    [InlineData(59, 59)]
    [InlineData(58.9, 60)]
    public void AnOpeningStartsWhereTheProgrammeDoes(double programme, double decided)
        => Assert.Equal([(Opening, decided, 150d)], Decided(Readings.Seen(60, 150).Silent(programme), Context(starts: 60)));

    [Theory(DisplayName = "BR-CD-023: a theme that starts within two seconds of the recording's start, or ends within two of its end, reaches it")]
    [InlineData(2, 92, Opening, 0, 92)]
    [InlineData(2.1, 92.1, Opening, 2.1, 92.1)]
    [InlineData(1708, 1798, Ending, 1708, 1800)]
    [InlineData(1707.9, 1797.9, Ending, 1707.9, 1797.9)]
    public void AThemeReachesTheRecordingsEdge(double from, double to, SegmentKind kind, double starts, double ends)
        => Assert.Equal([(kind, starts, ends)], Decided(Readings.Seen(from, to)));

    [Fact(DisplayName = "nothing is decided without readings, a context, candidates and adverts")]
    public void NothingIsDecidedWithoutWhatItReads()
    {
        SegmentEvidence evidence = Readings.Evidence();
        IReadOnlyList<BoundaryCandidate> candidates = BoundaryCandidates.Find(evidence);
        AdvertRules adverts = AdvertRules.Of(candidates, evidence, Context());

        Assert.Throws<ArgumentNullException>(() => ThemeRules.Of(null!, Context(), candidates, adverts));
        Assert.Throws<ArgumentNullException>(() => ThemeRules.Of(evidence, null!, candidates, adverts));
        Assert.Throws<ArgumentNullException>(() => ThemeRules.Of(evidence, Context(), null!, adverts));
        Assert.Throws<ArgumentNullException>(() => ThemeRules.Of(evidence, Context(), candidates, null!));
    }

    [Fact(DisplayName = "BR-CD-038: the kind no other rule decided is decided by the captions, and what the others decided stays as it was")]
    public void TheCaptionsDecideWhatIsLeft()
    {
        SyntheticReadings readings = Readings.Seen(60, 150).Changing(1700, 90).Changing(1740, 90).WithoutTheLogo(second => second is >= 200 and < 240 or >= 1700 and < 1740);

        Assert.Equal([(Opening, 60d, 150d)], Decided(readings));
        Assert.Equal([(Opening, 60d, 150d), (Ending, 1700d, 1740d)], Decided(readings.Singing((200, 240), (1700, 1740))));
    }

    [Fact(DisplayName = "BR-CD-038: the captions decide in a programme of any genre, without another episode")]
    public void TheCaptionsDecideInAnyGenre()
        => Assert.All(
            new[] { 0, 3, 5, 7, 8 },
            genre => Assert.Equal([(Opening, 60d, 100d), (Ending, 1700d, 1740d)], Decided(CaptionScenes.Sung((60, 100), (1700, 1740)), Context(genres: [new ProgrammeGenre(genre, 0)]))));

    [Fact(DisplayName = "BR-CD-038: of two songs that could both be the opening neither is, and the ending stays")]
    public void TwoSongsDecideNoOpening()
        => Assert.Equal([(Ending, 1700d, 1740d)], Decided(CaptionScenes.Sung((60, 100), (200, 240), (1700, 1740))));

    [Fact(DisplayName = "BR-CD-038: a song too short between its voices does not keep another from being the opening")]
    public void ASongTooShortLeavesTheOther()
        => Assert.Equal(
            [(Opening, 200d, 240d)],
            Decided(Readings.Filmed((60, 75), (200, 240)).Saying((0, Nothing), (60, Marks), (62, Nothing), (64, Marks), (75, Nothing), (200, Marks), (240, Nothing))));

    [Fact(DisplayName = "BR-CD-038: an opening by the captions that would end after the ending another rule decided has started is dropped, and the ending stays")]
    public void AnOpeningReachingIntoTheEndingIsDropped()
    {
        SegmentContext context = Context(ends: 900, genres: [new ProgrammeGenre(8, 0)]);
        SyntheticReadings readings = CaptionScenes.Sung((360, 382));

        Assert.Equal([(Opening, 360d, 382d)], Decided(readings, context));
        AssertDecided([(Ending, 376, 550)], Decided(readings, context with { Others = [Recorded(Readings.Showing(0, Length, AnotherFilm).ShowingAsHere(376, 550), ends: 900)] }));
    }

    [Fact(DisplayName = "BR-CD-038: an ending by the captions that would start before the opening another rule decided has ended is dropped, and the opening stays")]
    public void AnEndingInsideTheOpeningIsDropped()
    {
        SegmentContext context = Context(ends: 900, genres: [new ProgrammeGenre(8, 0)]);
        SyntheticReadings readings = CaptionScenes.Sung((528, 545));

        Assert.Equal([(Ending, 528d, 545d)], Decided(readings, context));
        AssertDecided([(Opening, 360, 535)], Decided(readings, context.ShownElsewhere((360, 535))));
    }

    private static void AssertDecided((SegmentKind Kind, double Starts, double Ends)[] told, (SegmentKind Kind, double Starts, double Ends)[] decided)
    {
        Assert.Equal(told.Select(theme => theme.Kind), decided.Select(theme => theme.Kind));
        Assert.All(told.Zip(decided), theme => Assert.Equal(theme.First.Starts, theme.Second.Starts, 0.5));
        Assert.All(told.Zip(decided), theme => Assert.Equal(theme.First.Ends, theme.Second.Ends, 0.5));
    }

    private static (SegmentKind Kind, double Starts, double Ends)[] Decided(SyntheticReadings readings, params CatalogHeard[] heard)
        => Decided(readings, Context(heard));

    private static (SegmentKind Kind, double Starts, double Ends)[] Decided(SyntheticReadings readings, SegmentContext context) => Told(Places(readings, context));

    private static IReadOnlyList<ThemePlace> Places(SyntheticReadings readings, SegmentContext context)
    {
        SegmentEvidence evidence = readings.Evidence();
        IReadOnlyList<BoundaryCandidate> candidates = BoundaryCandidates.Find(evidence, context);

        return ThemeRules.Of(evidence, context, candidates, AdvertRules.Of(candidates, evidence, context));
    }
}
