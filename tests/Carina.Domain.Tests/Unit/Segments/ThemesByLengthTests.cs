using Carina.Domain.Segments;

using static Carina.Domain.Tests.Unit.Segments.ThemeScenes;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class ThemesByLengthTests
{
    private const SegmentKind Opening = SegmentKind.Opening;

    private const SegmentKind Ending = SegmentKind.Ending;

    [Theory(DisplayName = "BR-CD-021: two changes of the picture where the sound is quiet, 90 seconds apart within 0.15 of a second, are the edges of an opening")]
    [InlineData(89.8, false)]
    [InlineData(89.85, true)]
    [InlineData(90, true)]
    [InlineData(90.15, true)]
    [InlineData(90.2, false)]
    public void NinetySecondsBetweenTwoChangesOfThePictureIsAnOpening(double lasts, bool found)
        => Assert.Equal(found ? [(Opening, 60d, 60 + lasts)] : [], Found(Readings.Seen(60, 60 + lasts)));

    [Theory(DisplayName = "BR-CD-021: the sound is quiet at -70 dBFS and below, for 0.3 to 5 seconds")]
    [InlineData(0.4, 139, false)]
    [InlineData(0.4, 140, true)]
    [InlineData(0.4, 254, true)]
    [InlineData(0.28, 140, false)]
    [InlineData(0.3, 140, true)]
    [InlineData(5, 140, true)]
    [InlineData(5.04, 140, false)]
    public void TheSoundIsQuietAtTheEdges(double lasting, byte level, bool found)
        => Assert.Equal(found ? [(Opening, 60d, 150d)] : [], Found(Readings.Seen(60).Quiet(149.86, 149.86 + lasting, level).Cut(150, 0.9)));

    [Theory(DisplayName = "BR-CD-021: the picture changes when its light moves by at least 8 of 255 from one frame to the next")]
    [InlineData(6.5, false)]
    [InlineData(7.5, true)]
    public void ThePictureChangesByEightOrMore(double moved, bool found)
        => Assert.Equal(found ? [(Opening, 60d, 150d)] : [], Found(Readings.Seen(60).QuietAround(150, 0.4, SyntheticReadings.Hushed).Cut(150, moved / 255)));

    [Theory(DisplayName = "BR-CD-021: the picture changes inside the quiet or no further than 0.05 of a second beside it")]
    [InlineData(59.7, 149.7, false)]
    [InlineData(59.75, 149.75, true)]
    [InlineData(60.25, 150.25, true)]
    [InlineData(60.3, 150.3, false)]
    public void ThePictureChangesInTheQuietOrRightBesideIt(double starts, double ends, bool found)
        => Assert.Equal(found ? [(Opening, starts, ends)] : [], Found(Readings.Seen(starts).QuietAround(150, 0.4, SyntheticReadings.Hushed).Cut(ends, 0.9)));

    [Fact(DisplayName = "BR-CD-021: where the picture changes more than once in a quiet, the pair whose weaker change is the strongest is taken, and of equal pairs the one nearest to 90 seconds")]
    public void TheClearestPairOfChangesIsTaken()
    {
        SyntheticReadings faint = Readings.QuietAround(60, 0.6, SyntheticReadings.Hushed).Cut(59.9, 0.1).Cut(60, 0.9).Seen(149.9);
        SyntheticReadings alike = Readings.QuietAround(60, 0.6, SyntheticReadings.Hushed).Cut(59.9, 0.9).Cut(60, 0.9).Seen(149.9);

        Assert.Equal([(Opening, 60d, 149.9)], Found(faint));
        Assert.Equal([(Opening, 59.9, 149.9)], Found(alike));
    }

    [Theory(DisplayName = "BR-CD-021: every change of the picture in the second quiet is tried too")]
    [InlineData(149.6, 150)]
    [InlineData(150, 150.4)]
    public void AnyChangeInTheSecondQuietMayBeTheEdge(double one, double another)
        => Assert.Equal([(Opening, 60d, 150d)], Found(Readings.Seen(60).QuietAround(150, 1, SyntheticReadings.Hushed).Cut(one, 0.9).Cut(another, 0.9)));

    [Theory(DisplayName = "BR-CD-021: where the picture does not change, the digital silence that comes 89.5 seconds after another one ends, within a quarter of a second, makes an opening from the middle of the one to the middle of the other")]
    [InlineData(148.74, 149.24, false)]
    [InlineData(148.76, 149.26, true)]
    [InlineData(149, 150, true)]
    [InlineData(149.74, 150.24, true)]
    [InlineData(149.76, 150.26, false)]
    public void TwoDigitalSilencesAreTheEdgesOfAnOpening(double from, double to, bool found)
        => Assert.Equal(found ? [(Opening, 59.75, Math.Round((from + to) / 2, 3))] : [], Found(Readings.Quiet(59.5, 60).Quiet(from, to)));

    [Theory(DisplayName = "BR-CD-021: a digital silence that edges an opening without a change of the picture lasts 0.4 to 5 seconds")]
    [InlineData(0.36, false)]
    [InlineData(0.4, true)]
    [InlineData(5, true)]
    [InlineData(5.04, false)]
    public void TheDigitalSilenceIsAsLongAsAnAdvertsEdge(double lasting, bool found)
        => Assert.Equal(found ? 1 : 0, Found(Readings.Quiet(60 - lasting, 60).Quiet(149.5, 150)).Length);

    [Fact(DisplayName = "BR-CD-021: a quiet that stands for sound that never came edges nothing, whether the picture changes there or not")]
    public void LostSoundEdgesNothing()
    {
        Assert.Empty(Found(Readings.Seen(60).Lost(149.8, 150.2).Cut(150, 0.9)));
        Assert.Empty(Found(Readings.Quiet(59.5, 60).Lost(149.5, 150)));
        Assert.Empty(Found(Readings.Seen(60).Quiet(149.7, 150.5, SyntheticReadings.Hushed).Lost(149.5, 149.7).Cut(150, 0.9)));
    }

    [Theory(DisplayName = "BR-CD-021: an opening starts from 15 seconds before the guide's start to six minutes after it")]
    [InlineData(44.95, false)]
    [InlineData(45, true)]
    [InlineData(420, true)]
    [InlineData(420.05, false)]
    public void AnOpeningStartsByTheGuidesStart(double starts, bool found)
        => Assert.Equal(found ? [(Opening, starts, starts + 90)] : [], Found(Readings.Seen(starts, starts + 90), Context(starts: 60)));

    [Theory(DisplayName = "BR-CD-021: an ending ends from six minutes before the guide's end to 15 seconds after it")]
    [InlineData(1379.95, false)]
    [InlineData(1380, true)]
    [InlineData(1755, true)]
    [InlineData(1755.05, false)]
    public void AnEndingEndsByTheGuidesEnd(double ends, bool found)
        => Assert.Equal(found ? [(Ending, Math.Round(ends - 90, 2), ends)] : [], Found(Readings.Seen(ends - 90, ends), Context(ends: 1740)));

    [Theory(DisplayName = "BR-CD-021: what lies in the first half of the programme is an opening and what lies in the second an ending, and without the guide the recording's edges stand for the programme's")]
    [InlineData(200d, 700d, 404.9, SegmentKind.Opening)]
    [InlineData(200d, 700d, 405, SegmentKind.Ending)]
    [InlineData(null, null, 200, SegmentKind.Opening)]
    [InlineData(null, null, 1700, SegmentKind.Ending)]
    public void TheHalfOfTheProgrammeTellsWhichItIs(double? programmeStarts, double? programmeEnds, double starts, SegmentKind kind)
        => Assert.Equal([(kind, starts, starts + 90)], Found(Readings.Seen(starts, starts + 90), Context(starts: programmeStarts, ends: programmeEnds)));

    [Fact(DisplayName = "BR-CD-021: six adverts of 15 seconds in a row are no opening")]
    public void NinetySecondsOfAdvertsAreNoOpening()
        => Assert.Empty(Found(Readings.Silent(60, 75, 90, 105, 120, 135, 150)));

    [Theory(DisplayName = "BR-CD-021: a place that reaches into adverts by more than a second is none")]
    [InlineData(151, true)]
    [InlineData(151.05, false)]
    public void APlaceThatReachesIntoAdvertsIsNone(double ends, bool found)
        => Assert.Equal(found ? [(Opening, ends - 90, ends)] : [], Found(Readings.Silent(150, 165, 180).Seen(ends - 90).Cut(ends, 0.9).QuietAround(ends, 0.4, SyntheticReadings.Hushed)));

    [Theory(DisplayName = "BR-CD-021: the seconds a place reaches into adverts are added up over all of them")]
    [InlineData(60.5, 149.5, true)]
    [InlineData(60.7, 149.3, false)]
    public void WhatReachesIntoAdvertsIsAddedUp(double ended, double started, bool found)
    {
        SyntheticReadings readings = Readings.Seen(60, 150).QuietAround(ended - 30, 0.4).QuietAround(ended - 15, 0.4).QuietAround(started + 15, 0.4).QuietAround(started + 30, 0.4);

        Assert.Equal(found ? [(Opening, 60d, 150d)] : [], Found(readings.Silent(ended, started)));
    }

    [Theory(DisplayName = "BR-CD-021: what a place and the adverts beside it share of the digital silence between them is not counted, however long that silence is")]
    [InlineData(60, true)]
    [InlineData(60.04, true)]
    [InlineData(60.06, false)]
    public void TheSilenceBesideAdvertsIsNotCounted(double silent, bool found)
    {
        (SegmentKind, double, double)[] opening = found ? [(Opening, 60d, 150d)] : [];

        Assert.Equal(opening, Found(Readings.Seen(60, 150).Quiet(silent, silent + 2.4).Silent(silent + 1.2 - 30, silent + 1.2 - 15)));
        Assert.Equal(opening, Found(Readings.Seen(60, 150).Quiet(210 - silent - 2.4, 210 - silent).Silent(210 - silent - 1.2 + 15, 210 - silent - 1.2 + 30)));
    }

    [Theory(DisplayName = "BR-CD-021: a place that starts more than a second before the programme does is none")]
    [InlineData(61, true)]
    [InlineData(61.05, false)]
    public void AnOpeningStartsNoEarlierThanTheProgramme(double programme, bool found)
        => Assert.Equal(found ? [(Opening, 60d, 150d)] : [], Found(Readings.Seen(60, 150).Silent(programme), Context(starts: 60)));

    [Theory(DisplayName = "BR-CD-021: in a programme of no known genre, 90 seconds from the end of adverts to the start of others are a part of it like any other, and no theme; anime has its ending there")]
    [InlineData(true, 1600, 1690, true)]
    [InlineData(false, 1600, 1690, false)]
    [InlineData(false, 1599, 1691, false)]
    [InlineData(false, 1598.9, 1690, true)]
    [InlineData(false, 1600, 1691.1, true)]
    public void APartBetweenAdvertsIsNoThemeWithoutAGenre(bool anime, double ended, double started, bool found)
    {
        SyntheticReadings readings = Readings.Seen(1600, 1690).Silent(ended - 30, ended - 15, ended, started, started + 15, started + 30);

        Assert.Equal(found ? [(Ending, 1600d, 1690d)] : [], Found(readings, Context(genres: anime ? [Anime] : [])));
    }

    [Fact(DisplayName = "BR-CD-021: in a programme of no known genre, a part that shares its silences with the adverts at both its edges lies between them, however long those silences are")]
    public void APartBetweenLongSilencesIsNoThemeWithoutAGenre()
    {
        SyntheticReadings readings = Readings.Seen(1600, 1690).Quiet(1597.6, 1600).Silent(1568.8, 1583.8).Quiet(1690, 1692.4).Silent(1706.2, 1721.2);

        Assert.Empty(Found(readings, Context(genres: [])));
        Assert.Equal([(Ending, 1600d, 1690d)], Found(readings));
    }

    [Theory(DisplayName = "BR-CD-021: in a programme of no known genre, a part between adverts is no theme though a silence cuts its last seconds off")]
    [InlineData(1684.8)]
    [InlineData(1679.8)]
    public void APartBetweenAdvertsIsNoThemeWhateverCutsItsEnd(double inside)
    {
        SyntheticReadings readings = Readings.Seen(1600, 1690).Silent(1570, 1585, 1600, inside, 1690, 1705, 1720);

        Assert.Empty(Found(readings, Context(genres: [])));
        Assert.Equal([(Ending, 1600d, inside)], Found(readings));
    }

    [Theory(DisplayName = "BR-CD-021: in a programme of no known genre, 90 seconds with adverts at one edge alone are a theme")]
    [InlineData(1570)]
    [InlineData(1690)]
    public void AdvertsAtOneEdgeLeaveATheme(double adverts)
        => Assert.Equal([(Ending, 1600d, 1690d)], Found(Readings.Silent(adverts, adverts + 15, adverts + 30).Seen(1600, 1690), Context(genres: [])));

    [Theory(DisplayName = "BR-CD-021: in a programme of no known genre, what lies before the programme is no advert beside an opening it starts with, unless adverts end there")]
    [InlineData(38, true)]
    [InlineData(45, false)]
    public void WhatLiesBeforeTheProgrammeIsNoAdvertBesideAnOpening(double silent, bool found)
        => Assert.Equal(
            found ? [(Opening, 60d, 150d)] : [],
            Found(Readings.Seen(60, 150).Silent(30, silent, 60, 150, 165, 180), Context(starts: 60, genres: [])));

    [Theory(DisplayName = "BR-CD-021: a silence inside, as far from either edge as an advert is long within half a second, tells adverts from an opening")]
    [InlineData(74.4, true)]
    [InlineData(74.5, false)]
    [InlineData(75.5, false)]
    [InlineData(75.6, true)]
    [InlineData(89.4, true)]
    [InlineData(89.5, false)]
    [InlineData(90.5, false)]
    [InlineData(90.6, true)]
    [InlineData(100, true)]
    [InlineData(105, false)]
    [InlineData(119.4, true)]
    [InlineData(119.5, false)]
    [InlineData(120.5, false)]
    [InlineData(120.6, true)]
    [InlineData(134.4, true)]
    [InlineData(134.5, false)]
    [InlineData(135.5, false)]
    [InlineData(135.6, true)]
    public void ASilenceAnAdvertAwayFromAnEdgeIsNotInsideAnOpening(double inside, bool found)
        => Assert.Equal(found ? [(Opening, 60d, 150d)] : [], Found(Readings.Seen(60, 150).Silent(inside)));

    [Theory(DisplayName = "BR-CD-021: a silence 5 or 10 seconds before the end, within half a second, leaves what follows it, the sponsor's screen, to the programme")]
    [InlineData(145, 145)]
    [InlineData(144.5, 144.5)]
    [InlineData(144.4, 150)]
    [InlineData(145.5, 145.5)]
    [InlineData(145.6, 150)]
    [InlineData(140, 140)]
    [InlineData(139.5, 139.5)]
    [InlineData(139.4, 150)]
    [InlineData(140.6, 150)]
    public void TheSponsorsScreenIsLeftToTheProgramme(double silent, double ends)
    {
        IReadOnlyList<ThemePlace> places = Around(Readings.Seen(60, 150).Silent(silent), Context(), ThemesByLength.Find);

        Assert.Equal([(Opening, 60d, ends)], Told(places));
        Assert.Equal(TimeSpan.FromSeconds(150), places.Single().SlotEnds);
    }

    [Theory(DisplayName = "BR-CD-021: what lies before the 5 or 10 seconds that are decided as an announcement is no opening, though it ends 90 seconds after a silence with them")]
    [InlineData(145)]
    [InlineData(140)]
    public void WhatLiesBeforeAnAnnouncementIsNoTheme(double silent) => Assert.Empty(Found(Readings.Seen(60, 150).Silent(silent, 150, 165, 180)));

    [Theory(DisplayName = "BR-CD-021: a place measured by the picture is not measured again by the silences it changes in, however long those last")]
    [InlineData(57.4, 60, 60)]
    [InlineData(55.2, 60, 60)]
    [InlineData(57.4, 60, 57.35)]
    [InlineData(57.4, 60, 60.05)]
    [InlineData(59, 60, 59.5)]
    public void ThePictureAndItsSilencesMeasureOnePlace(double from, double to, double changed)
    {
        SyntheticReadings readings = Readings.Quiet(from, to).Cut(changed, 0.9).Quiet(changed + 89.8, changed + 90.3).Cut(changed + 90, 0.9);

        Assert.Equal([(Opening, changed, changed + 90)], Found(readings));
    }

    [Fact(DisplayName = "BR-CD-021: a place the picture rules out is not taken by the silences it changes in, though from the middle of the first of them nothing rules it out")]
    public void WhatThePictureRulesOutStaysRuledOut()
    {
        SyntheticReadings readings = Readings.Quiet(57, 60).Quiet(149.4, 150.4).Silent(74.9);

        Assert.Equal([(Opening, 58.5, 149.9)], Found(readings));
        Assert.Empty(Found(readings.Cut(59.9, 0.9).Cut(149.9, 0.9)));
    }

    [Fact(DisplayName = "BR-CD-021: a place whose picture changes in one alone of two silences 90 seconds apart is another place than theirs")]
    public void ThePictureInOneSilenceAloneMeasuresAnotherPlace()
    {
        SyntheticReadings inTheFirst = Readings.Quiet(57.4, 60).Cut(57.5, 0.9).Seen(147.5).Quiet(149.5, 150);
        SyntheticReadings inTheLast = Readings.Quiet(59.5, 60).Seen(62.4).Quiet(149.5, 152.5).Cut(152.4, 0.9);

        Assert.Equal([(Opening, 57.5, 147.5), (Opening, 58.7, 149.75)], Found(inTheFirst));
        Assert.Equal([(Opening, 62.4, 152.4), (Opening, 59.75, 151d)], Found(inTheLast));
    }

    [Fact(DisplayName = "BR-CD-021: with silences both 10 and 5 seconds before the end, everything from the first is left to the programme")]
    public void TheSponsorsScreenStartsAtTheFirstSilence()
        => Assert.Equal([(Opening, 60d, 140d)], Found(Readings.Seen(60, 150).Silent(140, 145)));

    [Fact(DisplayName = "BR-CD-021: places measured by the picture come before those measured by silences, the nearest to 90 seconds first among the former, and among the latter the one whose second silence is the nearest to 89.5 seconds after the first")]
    public void ThePlacesComeWithTheSurestFirst()
    {
        SyntheticReadings readings = Readings.Seen(20, 110.1, 120, 210.05).Quiet(229.5, 230).Quiet(319.6, 320.1).Quiet(339.5, 340).Quiet(429, 429.5);

        Assert.Equal(
            [(Opening, 120d, 210.05), (Opening, 20d, 110.1), (Opening, 339.75, 429.25), (Opening, 229.75, 319.85)],
            Found(readings));
    }

    [Fact(DisplayName = "BR-CD-021: an opening and an ending are found in a recording of a first episode, with nothing known from any other")]
    public void AFirstEpisodeHasBoth()
        => Assert.Equal([(Opening, 60d, 150d), (Ending, 1600d, 1690d)], Found(Readings.Seen(60, 150, 1600, 1690)));

    [Fact(DisplayName = "nothing is found without readings and what surrounds them")]
    public void NothingIsFoundWithoutReadings()
    {
        SegmentEvidence evidence = Readings.Evidence();
        ThemeSurroundings around = Surroundings(evidence, Context());

        Assert.Throws<ArgumentNullException>(() => ThemesByLength.Find(null!, around));
        Assert.Throws<ArgumentNullException>(() => ThemesByLength.Find(evidence, null!));
    }

    private static (SegmentKind Kind, double Starts, double Ends)[] Found(SyntheticReadings readings, SegmentContext? context = null)
        => Told(Around(readings, context ?? Context(), ThemesByLength.Find));
}
