using Carina.Domain.Programmes;
using Carina.Domain.Segments;

using static Carina.Domain.Tests.Unit.Segments.CaptionScenes;
using static Carina.Domain.Tests.Unit.Segments.ThemeScenes;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class ThemesByCaptionTests
{
    private const SegmentKind Opening = SegmentKind.Opening;

    private const SegmentKind Ending = SegmentKind.Ending;

    [Fact(DisplayName = "BR-CD-038: a film with nothing but a song in its captions and without the logo is the opening near the start and the ending near the end, and is marked as found by its captions")]
    public void ASongWithoutTheLogoIsATheme()
    {
        IReadOnlyList<ThemePlace> found = Find(Sung((60, 100), (1700, 1740)));

        Assert.Equal([(Opening, 60d, 100d), (Ending, 1700d, 1740d)], Told(found));
        Assert.All(found, place => Assert.True(place.IsByCaption));
    }

    [Fact(DisplayName = "BR-CD-038: a song under the logo is none, nor is one in a recording without a logo or without caption lines")]
    public void WithoutTheLogoOrTheLinesNothingIsFound()
    {
        Assert.Empty(Find(Readings.Filmed((400, 410)).Singing((60, 100))));
        Assert.Empty(Find(Readings.Singing((60, 100))));
        Assert.Empty(Find(Readings.Filmed((60, 100))));
    }

    [Theory(DisplayName = "BR-CD-038: a recording is used when the logo is shown in at least 92% of the seconds of the middle of its programme, from six minutes after its start to six minutes before its end")]
    [InlineData(400, 84, true)]
    [InlineData(400, 85, false)]
    [InlineData(300, 154, true)]
    [InlineData(300, 155, false)]
    [InlineData(1347, 200, true)]
    [InlineData(1346, 200, false)]
    public void TheLogoIsReadableInTheMiddle(int from, int seconds, bool found)
        => Assert.Equal(found, Find(Readings.Changing(100, 90).WithoutTheLogo(second => second is >= 60 and < 100 || (second >= from && second < from + seconds)).Singing((60, 100))).Count is 1);

    [Theory(DisplayName = "BR-CD-038: adverts and the second on either side of them are not counted in the middle")]
    [InlineData(81, true)]
    [InlineData(82, false)]
    public void AdvertsAreNotCountedInTheMiddle(int seconds, bool found)
        => Assert.Equal(found, Find(Readings.Silent(800, 815, 830, 845).WithoutTheLogo(second => second is >= 60 and < 100 or >= 799 and < 847 || (second >= 400 && second < 400 + seconds)).Singing((60, 100))).Count is 1);

    [Theory(DisplayName = "BR-CD-038: a recording with less than sixty seconds in the middle of its programme is not used")]
    [InlineData(789, true)]
    [InlineData(788, false)]
    public void TheMiddleIsAMinuteLong(double programmeEnds, bool found)
        => Assert.Equal(found, Find(Sung((60, 100)), Documentary(ends: programmeEnds)).Count is 1);

    [Theory(DisplayName = "BR-CD-038: an opening or an ending lasts from eleven and a half seconds to three minutes")]
    [InlineData(60, 71.5, true)]
    [InlineData(60, 71.45, false)]
    [InlineData(60, 240, true)]
    [InlineData(60, 240.05, false)]
    public void AThemeIsOfALength(double from, double to, bool found)
        => Assert.Equal(found, Find(Sung((from, to))).Count is 1);

    [Theory(DisplayName = "BR-CD-038: the logo is gone from at least 60% of an opening or an ending, read 0.6 of a second away from its edges")]
    [InlineData(15, true)]
    [InlineData(16, false)]
    public void TheLogoIsGoneFromMostOfIt(int shown, bool found)
    {
        int[] again = [.. Enumerable.Range(0, shown).Select(at => 64 + (at * 2))];

        Assert.Equal(found, Find(Readings.WithoutTheLogo(second => second is >= 60 and < 110 && !again.Contains(second)).Singing((60, 100))).Count is 1);
    }

    [Theory(DisplayName = "BR-CD-038: no scene with the logo on is in an opening, before it or after it, though the line of the song starts early or lasts longer and no picture changes with the logo")]
    [InlineData(60, 100, 61d, 98.4)]
    [InlineData(75, 110, 76d, 108.4)]
    [InlineData(60, 90, null, null)]
    public void NoSceneWithTheLogoIsInATheme(int leaves, int returns, double? starts, double? ends)
        => Assert.Equal(
            starts is { } from && ends is { } to ? [(Opening, from, to)] : [],
            Told(Find(Readings.WithoutTheLogo(second => second >= leaves && second < returns).Singing((50, 120)))));

    [Fact(DisplayName = "BR-CD-038: a scene with the logo on just after the line of a song started is in no opening")]
    public void ASceneSoonAfterTheLineStartsIsInNoTheme()
        => Assert.Empty(Find(Readings.WithoutTheLogo(second => second is 59 or 60 or 61 or >= 73 and < 110).Singing((60, 110))));

    [Theory(DisplayName = "BR-CD-038: an opening starts from 15 seconds before the guide's start to six minutes after it, and an ending ends from six minutes before the guide's end to 15 seconds after it")]
    [InlineData(460, 500, 100, 1790, Opening)]
    [InlineData(461, 500, 100, 1790, null)]
    [InlineData(85, 125, 100, 1790, Opening)]
    [InlineData(84, 125, 100, 1790, null)]
    [InlineData(1400, 1430, 10, 1790, Ending)]
    [InlineData(1400, 1429, 10, 1790, null)]
    [InlineData(1680, 1715, 10, 1700, Ending)]
    [InlineData(1680, 1716, 10, 1700, null)]
    public void AThemeLiesNearTheEdgesOfItsProgramme(double from, double to, double starts, double ends, SegmentKind? kind)
        => Assert.Equal(kind is { } theme ? [(theme, from, to)] : [], Told(Find(Sung((from, to)), Documentary(starts, ends))));

    [Theory(DisplayName = "BR-CD-038: a song is no theme when more than a second of it lies in adverts, as one ending in a silence of theirs")]
    [InlineData(102.5, 60.0, 101.6)]
    [InlineData(103.5, null, null)]
    public void AThemeDoesNotReachIntoAdverts(double silence, double? starts, double? ends)
        => Assert.Equal(
            starts is { } from && ends is { } to ? [(Opening, from, to)] : [],
            Told(Find(Readings.Changing(60, 90).Quiet(100, 110, SyntheticReadings.DiedAway).QuietAround(101.6, 0.44).Silent(116.6, 131.6).QuietAround(silence, 0.6).WithoutTheLogo(second => second is >= 60 and < 132).Singing((60, 100)))));

    [Fact(DisplayName = "BR-CD-038: a song is no theme when more than a second of it lies in what the programme says about its next episode")]
    public void APreviewIsNoTheme()
    {
        Assert.Empty(Find(Sung((1700, 1745)).QuietAround(1702, 2.6).QuietAround(1717, 1.4)));
        Assert.Equal([(Ending, 1700d, 1745d)], Told(Find(Sung((1700, 1745)).QuietAround(1702, 2.6).QuietAround(1716, 1.4))));
    }

    [Fact(DisplayName = "BR-CD-038, BR-CD-022: the sponsors' screens are taken off both ends")]
    public void TheSponsorsAreTakenOff()
    {
        ThemePlace found = Assert.Single(Find(Sung((60, 130)).Sponsored(60).Sponsored(120)));

        Assert.Equal([(Opening, 70d, 120d)], Told([found]));
        Assert.Equal(130, found.SlotEnds.TotalSeconds);
    }

    [Fact(DisplayName = "BR-CD-038, BR-CD-037: a sponsors' screen given back to the programme by its letters is taken off, and the ending before it stays")]
    public void TheSponsorsGivenBackAreTakenOff()
    {
        SyntheticReadings readings = Sung((1700, 1760)).Sponsored(1750).QuietAround(1750, 0.44).QuietAround(1760, 0.44);
        SegmentContext sold = Context([Advert(1750, 1760)], genres: [new ProgrammeGenre(8, 0)]);

        Assert.Equal([(Ending, 1700d, 1750d)], Told(Find(readings, sold)));
        Assert.Equal([(Ending, 1700d, 1750d)], Told(Find(readings, sold with { Seen = [new SeenPlace(TimeSpan.FromSeconds(1750), TimeSpan.FromSeconds(1760), true)] })));
    }

    [Theory(DisplayName = "BR-CD-038, BR-CD-023: a film reaches the start of the recording when its line starts within 0.3 of a second of it, and not when words are shown between them")]
    [InlineData(0.3, null, 0)]
    [InlineData(0.35, null, 0.85)]
    [InlineData(0.3, 0.1, 0.8)]
    public void AFilmReachesTheRecordingsStart(double line, double? wordsEnd, double starts)
        => Assert.Equal(
            [(Opening, starts, 40d)],
            Told(Find(Readings.Changing(40, 90).WithoutTheLogo(second => second < 40).Saying((0, wordsEnd is null ? Nothing : Words), (wordsEnd ?? 0.1, Nothing), (line, Marks), (40, Nothing)))));

    [Theory(DisplayName = "BR-CD-038, BR-CD-023: a film reaches the end of the recording two seconds after it when nothing but the dying song is heard until there")]
    [InlineData(1800, 1800)]
    [InlineData(1799.5, 1799)]
    [InlineData(1798.2, 1798)]
    public void AFilmReachesTheRecordingsEnd(double sound, double ends)
        => Assert.Equal(
            [(Ending, 1700d, ends)],
            Told(Find(Readings.Quiet(1798, sound, SyntheticReadings.DiedAway).QuietAround(1799, 0.6).Changing(1700, 90).WithoutTheLogo(second => second >= 1700).Singing((1700, 1798)))));

    [Theory(DisplayName = "BR-CD-038, BR-CD-023: a film ending within a second of adverts reaches them, unless words are shown or another sound is heard between them")]
    [InlineData(null, 110, 101.4)]
    [InlineData(103.0, 110, 101.4)]
    [InlineData(101.0, 110, 99.5)]
    [InlineData(null, 101.1, 100.5)]
    [InlineData(null, 100.1, 100)]
    public void AFilmReachesTheAdvertsBesideIt(double? words, double sound, double ends)
    {
        SyntheticReadings readings = Readings.Changing(60, 90).Quiet(100, sound, SyntheticReadings.DiedAway).QuietAround(100.5, 0.6).QuietAround(101.4, 0.44).Silent(116.4, 131.4).WithoutTheLogo(second => second is >= 60 and < 132);

        ThemePlace found = Assert.Single(Find(words is { } at ? readings.Saying((0, Nothing), (60, Marks), (100, Nothing), (at, Words)) : readings.Singing((60, 100))));

        Assert.Equal([(Opening, 60d, ends)], Told([found]));
        Assert.Equal(found.Ends, found.SlotEnds);
    }

    [Theory(DisplayName = "BR-CD-038: whatever is spoken stays: no line of words lies in an opening or an ending, and none starts within a second and a half after one that ends as the logo returns")]
    [InlineData(CaptionLineKind.Words)]
    [InlineData(CaptionLineKind.SongMarkAndWords)]
    public void WhateverIsSpokenStays(CaptionLineKind words)
        => Assert.Equal(
            [(Opening, 80.5, 120.5)],
            Told(Find(Readings.Filmed((60, 140)).Saying((0, Nothing), (60, Marks), (70, words), (80, Marks), (122, words), (130, Marks)))));

    [Fact(DisplayName = "BR-CD-038: what lies between two lines of a song is told as a voice, so that only the longest part of the film whose lines all mark a song is left")]
    public void WhatNoLineVouchesForIsToldAsAVoice()
    {
        ThemePlace found = Assert.Single(Find(Readings.Filmed((60, 140)).Saying((0, Nothing), (60, Marks), (80, Nothing), (83, Marks), (140, Nothing))));

        Assert.Equal((60, 140), (found.Starts.TotalSeconds, found.Ends.TotalSeconds));
        Assert.Equal([(80, 83)], Voices(found));
        Assert.Equal((83.5, 140), (found.WithoutVoices()?.Starts.TotalSeconds, found.WithoutVoices()?.Ends.TotalSeconds));
    }

    [Theory(DisplayName = "BR-CD-038: a song whose longest part between the voices is shorter than 11.5 seconds is no theme")]
    [InlineData(75, 0)]
    [InlineData(76, 1)]
    public void APartShorterThanAThemeIsNone(double ends, int told)
    {
        SyntheticReadings readings = Readings.Filmed((60, ends)).Saying((0, Nothing), (60, Marks), (62, Nothing), (64, Marks), (ends, Nothing));

        Assert.Equal(told, Find(readings).Count);
        Assert.Equal(told, SegmentDetector.Detect(readings.Evidence(), CaptionScenes.Documentary(), null).Segments.Count(segment => segment.Kind is Opening));
    }

    [Fact(DisplayName = "nothing is found without readings and what lies around")]
    public void NothingIsFoundWithoutWhatItReads()
    {
        SegmentEvidence evidence = Sung((60, 100)).Evidence();

        Assert.Throws<ArgumentNullException>(() => ThemesByCaption.Find(null!, Surroundings(evidence, Documentary())));
        Assert.Throws<ArgumentNullException>(() => ThemesByCaption.Find(evidence, null!));
    }

    private static (double From, double To)[] Voices(ThemePlace place) => [.. place.Voices.Select(voice => (voice.Starts.TotalSeconds, voice.Ends.TotalSeconds))];

    private static IReadOnlyList<ThemePlace> Find(SyntheticReadings readings, SegmentContext? context = null) => Around(readings, context ?? Documentary(), ThemesByCaption.Find);
}
