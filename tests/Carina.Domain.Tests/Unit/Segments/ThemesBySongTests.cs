using Carina.Domain.Segments;

using static Carina.Domain.Tests.Unit.Segments.ThemeScenes;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class ThemesBySongTests
{
    private const SegmentKind Opening = SegmentKind.Opening;

    private const SegmentKind Ending = SegmentKind.Ending;

    private static readonly CatalogEntryId Entry = CatalogEntryId.New();

    [Fact(DisplayName = "BR-CD-022: a song known for the opening or the ending of its series is one where it is heard, from its first sound to its last where no silence is near")]
    public void AKnownSongIsATheme()
        => Assert.Equal([(Opening, 61d, 131d), (Ending, 1600d, 1670d)], Found(Readings, Song(61, 131), Song(1600, 1670, Ending)));

    [Theory(DisplayName = "BR-CD-022: a sound known for anything else, or for nothing, is no theme")]
    [InlineData(SegmentKind.Programme)]
    [InlineData(SegmentKind.Break)]
    [InlineData(null)]
    public void ASoundKnownForAnythingElseIsNoTheme(SegmentKind? kind)
        => Assert.Empty(Found(Readings, Song(61, 131, kind)));

    [Theory(DisplayName = "BR-CD-022: an opening starts at the last silence in the 1.5 seconds before the song, or at a silence right after it began")]
    [InlineData(59.4, 61)]
    [InlineData(59.5, 59.5)]
    [InlineData(61.5, 61.5)]
    [InlineData(61.6, 61.6)]
    public void AnOpeningStartsAtTheSilenceBeforeItsSong(double silent, double starts)
        => Assert.Equal([(Opening, starts, 131d)], Found(Readings.Silent(silent), Song(61, 131)));

    [Theory(DisplayName = "BR-CD-022: an opening ends at the first silence in the 2.5 seconds after the song, or at a silence right before it ended")]
    [InlineData(130.4, 130.4)]
    [InlineData(130.5, 130.5)]
    [InlineData(133.5, 133.5)]
    [InlineData(133.6, 131)]
    public void AnOpeningEndsAtTheSilenceAfterItsSong(double silent, double ends)
        => Assert.Equal([(Opening, 61d, ends)], Found(Readings.Silent(silent), Song(61, 131)));

    [Fact(DisplayName = "BR-CD-022: of several silences before the song the last one is taken, and of several after it the first")]
    public void TheSilencesNearestToTheSongAreTaken()
        => Assert.Equal([(Opening, 61d, 131.4)], Found(Readings.Silent(60, 61, 131.4, 133), Song(61.2, 131)));

    [Theory(DisplayName = "BR-CD-022: beside digital silence of 0.4 seconds, what counts as a silence is -90 dBFS and below for 0.15 to 5 seconds that is no lost sound")]
    [InlineData(0.2, 179, false)]
    [InlineData(0.2, 180, true)]
    [InlineData(0.12, 180, false)]
    [InlineData(0.16, 180, true)]
    [InlineData(0.36, SoundLoudness.Silent, true)]
    public void AShortSilenceEdgesASongToo(double lasting, byte level, bool silent)
        => Assert.Equal([(Opening, silent ? 60d : 61, 131d)], Found(Readings.QuietAround(60, lasting, level), Song(61, 131)));

    [Fact(DisplayName = "BR-CD-022: neither a silence of more than five seconds nor one that stands for sound that never came edges a song")]
    public void ALongOrLostSilenceEdgesNoSong()
    {
        Assert.Equal([(Opening, 61d, 131d)], Found(Readings.Quiet(57.2, 62.4), Song(61, 131)));
        Assert.Equal([(Opening, 61d, 131d)], Found(Readings.Lost(59.8, 60.4), Song(61, 131)));
    }

    [Fact(DisplayName = "BR-CD-022: a short silence whose middle is within half a second of a digital silence's is that same silence")]
    public void AShortSilenceBesideACutIsTheSameSilence()
    {
        Assert.Equal([(Opening, 60d, 131d)], Found(Readings.QuietAround(60).QuietAround(60.5, 0.16, 180), Song(61, 131)));
        Assert.Equal([(Opening, 60.52, 131d)], Found(Readings.QuietAround(60).QuietAround(60.52, 0.16, 180), Song(61, 131)));
    }

    [Fact(DisplayName = "BR-CD-022: a hush that a digital silence is a part of is that same silence, however far their middles lie apart")]
    public void AHushAroundACutIsTheSameSilence()
    {
        Assert.Equal([(Opening, 60.2, 131d)], Found(Readings.Quiet(60, 60.4).Quiet(60.4, 62.9, 190), Song(61.6, 131)));
        Assert.Equal([(Opening, 61d, 151.3)], Found(Readings.Quiet(148.6, 151.1, 190).Quiet(151.1, 151.5), Song(61, 148.9)));
    }

    [Fact(DisplayName = "BR-CD-022: a hush away from the digital silences before and after it is a silence of its own")]
    public void AHushAwayFromTheCutsIsASilenceOfItsOwn()
        => Assert.Equal([(Opening, 60d, 132d)], Found(Readings.Silent(30, 300).QuietAround(60, 0.16, 180).QuietAround(132, 0.16, 180), Song(61, 131)));

    [Fact(DisplayName = "BR-CD-022: a song with silences inside it is cut at them, and the longest stretch is the theme")]
    public void ASongCutBySilencesIsItsLongestStretch()
        => Assert.Equal([(Opening, 80d, 152d)], Found(Readings.Silent(60, 80, 152, 163), Song(60.5, 162.5)));

    [Theory(DisplayName = "BR-CD-022: a theme by its song lasts 59 seconds to three minutes")]
    [InlineData(58.9, false)]
    [InlineData(59, true)]
    [InlineData(180, true)]
    [InlineData(180.1, false)]
    public void ASongLastsAMinuteToThree(double lasts, bool found)
        => Assert.Equal(found ? 1 : 0, Found(Readings, Song(61, 61 + lasts)).Length);

    [Fact(DisplayName = "BR-CD-022: a theme made for one minute is one when it is known by one sound with what is said right before it every week, cut at the silence between the two")]
    public void AThemeOfOneMinuteIsFoundWithWhatIsSaidBeforeIt()
        => Assert.Equal([(Opening, 60d, 119.75)], Found(Readings.QuietAround(60).Quiet(119.5, 120), Song(56, 119.5)));

    [Theory(DisplayName = "BR-CD-022: the sound of a theme made for one minute is as long as an advert's, so the catalog takes it for one and the theme is not found, while one made for two seconds more is")]
    [InlineData(60, CatalogKind.Cm, false)]
    [InlineData(62, CatalogKind.Opening, true)]
    public void ASoundAsLongAsAnAdvertIsNoTheme(double made, CatalogKind kind, bool found)
    {
        CatalogSeries series = new(1, "架空の物語", new DateTime(2026, 10, 5, 10, 0, 0, DateTimeKind.Utc));
        PlacedOccurrence[] weeks = [.. Enumerable.Range(0, 3).Select(week => CatalogSeries.At(Entry, series.Episode(week), 50, made - 1))];
        CatalogEstimate estimate = CatalogKinds.Estimate(TimeSpan.FromSeconds(made - 1), weeks, SeriesLinks.None).Estimate;
        SyntheticReadings readings = Readings.Quiet(60, 60.5).Quiet(60 + made - 0.5, 60 + made);

        Assert.Equal(kind, estimate.Kind);
        Assert.Equal(
            found ? [(Opening, 60.25, 60 + made - 0.25)] : [],
            Found(readings, new CatalogHeard(TimeSpan.FromSeconds(60.5), TimeSpan.FromSeconds(60 + made - 0.5), CatalogHeard.CountsAs(estimate.Kind), estimate.Confidence)));
    }

    [Theory(DisplayName = "BR-CD-022: sounds of a kind that follow each other within 0.3 of a second are one song")]
    [InlineData(0.3, 131)]
    [InlineData(0.31, 101)]
    public void SoundsThatFollowEachOtherAreOneSong(double apart, double ends)
        => Assert.Equal([(Opening, 21d, ends)], Found(Readings, Song(21, 101), Song(101 + apart, 131)));

    [Fact(DisplayName = "BR-CD-022: sounds that overlap are one song up to the last of their ends")]
    public void SoundsThatOverlapAreOneSong()
        => Assert.Equal([(Opening, 21d, 121d)], Found(Readings, Song(21, 121), Song(21, 61), Song(50, 90)));

    [Theory(DisplayName = "BR-CD-022: a sound of 12 seconds or less, which may be the sponsors being read out, is no part of a song")]
    [InlineData(12, 101)]
    [InlineData(12.1, 113.1)]
    public void AShortSoundIsNoPartOfASong(double lasts, double ends)
        => Assert.Equal([(Opening, 21d, ends)], Found(Readings, Song(21, 101), Song(101, 101 + lasts)));

    [Fact(DisplayName = "BR-CD-022: a song that lies where the other theme belongs is none, and neither is one away from both edges of the programme")]
    public void ASongLiesWhereItsKindBelongs()
    {
        Assert.Empty(Found(Readings, Song(61, 131, Ending), Song(1600, 1670)));
        Assert.Empty(Found(Readings, Song(371, 441), Song(1300, 1370, Ending)));
    }

    [Theory(DisplayName = "BR-CD-022: a song that reaches into adverts by more than a second is none")]
    [InlineData(151, true)]
    [InlineData(151.1, false)]
    public void ASongThatReachesIntoAdvertsIsNone(double ends, bool found)
        => Assert.Equal(found ? [(Opening, 80d, ends)] : [], Found(Readings, Song(80, ends), Advert(150, 180)));

    [Fact(DisplayName = "BR-CD-022: two still pictures of 5 seconds at the end of a song are the sponsors' screen, which is left to the programme")]
    public void TheSponsorsScreenIsLeftToTheProgramme()
    {
        IReadOnlyList<ThemePlace> places = Around(Readings.Sponsored(121), Context([Song(51, 131)]), (evidence, around) => ThemesBySong.Find(evidence, [Song(51, 131)], around));

        Assert.Equal([(Opening, 51d, 121d)], Told(places));
        Assert.Equal(TimeSpan.FromSeconds(131), places.Single().SlotEnds);
    }

    [Theory(DisplayName = "BR-CD-022: it is without its sponsors' screen that a song lasts 59 seconds to three minutes")]
    [InlineData(62, 121, true)]
    [InlineData(62.5, 121, false)]
    [InlineData(21, 201, true)]
    [InlineData(21, 201.5, false)]
    public void ASongLastsAMinuteToThreeWithoutTheSponsors(double starts, double sponsors, bool found)
        => Assert.Equal(found ? [(Opening, starts, sponsors)] : [], Found(Readings.Sponsored(sponsors), Song(starts, sponsors + 10)));

    [Fact(DisplayName = "BR-CD-022: it is with its sponsors' screen that an ending ends in the last six minutes of the programme")]
    public void AnEndingEndsWithItsSponsors()
        => Assert.Equal([(Ending, 1350d, 1425d)], Found(Readings.Sponsored(1425), Song(1350, 1435, Ending)));

    [Theory(DisplayName = "BR-CD-022: a song whose sponsors' screen lies in adverts reaches into them")]
    [InlineData(131, true)]
    [InlineData(121, false)]
    public void ASongWhoseSponsorsAreAdvertsIsNone(double adverts, bool found)
        => Assert.Equal(
            found ? [(Opening, 51d, 121d)] : [],
            Found(Readings.Sponsored(121), Song(51, 131), Advert(adverts, adverts + 30)));

    [Fact(DisplayName = "nothing is found without readings, a catalog and what surrounds them")]
    public void NothingIsFoundWithoutReadings()
    {
        SegmentEvidence evidence = Readings.Evidence();
        ThemeSurroundings around = Surroundings(evidence, Context());

        Assert.Throws<ArgumentNullException>(() => ThemesBySong.Find(null!, [], around));
        Assert.Throws<ArgumentNullException>(() => ThemesBySong.Find(evidence, null!, around));
        Assert.Throws<ArgumentNullException>(() => ThemesBySong.Find(evidence, [], null!));
    }

    private static (SegmentKind Kind, double Starts, double Ends)[] Found(SyntheticReadings readings, params CatalogHeard[] heard)
        => Told(Around(readings, Context(heard), (evidence, around) => ThemesBySong.Find(evidence, heard, around)));
}
