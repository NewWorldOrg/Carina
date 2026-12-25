using Carina.Domain.Programmes;
using Carina.Domain.Segments;

using static Carina.Domain.Tests.Unit.Segments.ThemeScenes;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class ThemeCandidatesTests
{
    private const SegmentKind Opening = SegmentKind.Opening;

    private const SegmentKind Ending = SegmentKind.Ending;

    [Theory(DisplayName = "BR-CD-024: two quiet places 55 to 130 seconds apart make a candidate")]
    [InlineData(54.9, false)]
    [InlineData(55, true)]
    [InlineData(100, true)]
    [InlineData(130, true)]
    [InlineData(130.1, false)]
    public void TwoQuietPlacesMakeACandidate(double lasts, bool found)
        => Assert.Equal(found ? [(Opening, 60d, 60 + lasts)] : [], Found(Readings.Seen(60, 60 + lasts)));

    [Theory(DisplayName = "BR-CD-024: a quiet place is at -70 dBFS or below for 0.1 to 5 seconds")]
    [InlineData(0.4, 139, false)]
    [InlineData(0.4, 140, true)]
    [InlineData(0.4, 255, true)]
    [InlineData(0.08, 140, false)]
    [InlineData(0.1, 140, true)]
    [InlineData(5, 140, true)]
    [InlineData(5.02, 140, false)]
    public void AQuietPlaceIsQuietForAWhile(double lasting, byte level, bool found)
        => Assert.Equal(found ? 1 : 0, Found(Readings.Seen(60).Quiet(160, 160 + lasting, level)).Length);

    [Fact(DisplayName = "BR-CD-024: sound that was lost is no quiet place")]
    public void LostSoundIsNoQuietPlace()
        => Assert.Empty(Found(Readings.Seen(60).Lost(160, 160.4)));

    [Theory(DisplayName = "BR-CD-024: a quiet place lies where the picture changes most in it or within 0.05 of a second beside it, and in its middle where no change reaches 8 of 255")]
    [InlineData(160.2, 0.9, 160.2)]
    [InlineData(159.75, 0.9, 159.75)]
    [InlineData(160.25, 0.9, 160.25)]
    [InlineData(160.3, 0.9, 160)]
    [InlineData(160.2, 6.5 / 255, 160)]
    [InlineData(160.2, 7.5 / 255, 160.2)]
    public void AQuietPlaceLiesWhereThePictureChanges(double cut, double moved, double at)
        => Assert.Equal([(Opening, 60d, at)], Found(Readings.Seen(60).QuietAround(160, 0.4, SyntheticReadings.Hushed).Cut(cut, moved)));

    [Theory(DisplayName = "BR-CD-024: of several changes in a quiet place the greatest is taken, and the first of equal ones")]
    [InlineData(0.5, 0.9, 160.1)]
    [InlineData(0.9, 0.5, 159.9)]
    [InlineData(0.9, 0.9, 159.9)]
    public void TheGreatestChangeIsTaken(double first, double second, double at)
        => Assert.Equal([(Opening, 60d, at)], Found(Readings.Seen(60).QuietAround(160, 0.4, SyntheticReadings.Hushed).Cut(159.9, first).Cut(160.1, second)));

    [Fact(DisplayName = "BR-CD-024: every pair of quiet places is a candidate of its own, in the order of their starts and then of their ends")]
    public void EveryPairIsACandidate()
        => Assert.Equal([(Opening, 60d, 120d), (Opening, 60d, 180d), (Opening, 120d, 180d)], Found(Readings.Seen(60, 120, 180)));

    [Theory(DisplayName = "BR-CD-024: where a candidate lies says which kind it is, and one that lies at neither place is left out")]
    [InlineData(60, 160, Opening)]
    [InlineData(370, 470, Opening)]
    [InlineData(371, 471, null)]
    [InlineData(1329, 1429, null)]
    [InlineData(1330, 1430, Ending)]
    [InlineData(1690, 1790, Ending)]
    public void ItsPlaceSaysWhichKindItIs(double starts, double ends, SegmentKind? kind)
        => Assert.Equal(kind is { } told ? [(told, starts, ends)] : [], Found(Readings.Seen(starts, ends)));

    [Theory(DisplayName = "BR-CD-024: a candidate that lies in adverts for more than a second is left out, and one that starts within a second of their end starts with it")]
    [InlineData(101.1, new[] { 100, 101.1 })]
    [InlineData(101, new[] { 100, 100d })]
    [InlineData(99.1, new[] { 100, 100d })]
    [InlineData(98.9, new[] { 100d })]
    public void ACandidateInAdvertsIsLeftOut(double quiet, double[] starts)
        => Assert.Equal(starts, Found(Readings.Silent(70, 100).Seen(180).QuietAround(quiet, 0.4, SyntheticReadings.Hushed).Cut(quiet, 0.9)).Select(place => place.Starts).Order());

    [Theory(DisplayName = "BR-CD-024: a candidate with a silence in it as far from its start or its end as an advert is long is left out")]
    [InlineData(74.4, true)]
    [InlineData(74.6, false)]
    [InlineData(75.4, false)]
    [InlineData(75.6, true)]
    [InlineData(90, false)]
    [InlineData(105, false)]
    [InlineData(120, false)]
    [InlineData(110, true)]
    [InlineData(80, true)]
    [InlineData(145, false)]
    [InlineData(130, false)]
    [InlineData(115, false)]
    [InlineData(100, false)]
    public void ASilenceAnAdvertAwayLeavesItOut(double silence, bool found)
        => Assert.Equal(found, Found(Readings.Seen(60, 160).Silent(silence)).Contains((Opening, 60d, 160d)));

    [Theory(DisplayName = "BR-CD-024: the silences at its own start and end lie in no candidate, though one made for a minute has them as far from its other end as an advert is long")]
    [InlineData(59.75)]
    [InlineData(60)]
    [InlineData(60.25)]
    public void TheSilencesAtItsEndsLieInNoCandidate(double lasts)
        => Assert.Equal(
            [(Opening, 60d, 60 + lasts)],
            Found(Readings.Quiet(60, 60.5).Cut(60, 0.9).Quiet(60 + lasts - 0.5, 60 + lasts).Cut(60 + lasts, 0.9)));

    [Theory(DisplayName = "BR-CD-024: a candidate ends before the sponsors' pictures at its end, and its clues are those of all of it")]
    [InlineData(150, 150)]
    [InlineData(140, 160)]
    public void ACandidateEndsBeforeTheSponsors(double sponsors, double ends)
    {
        ThemeCandidate candidate = Assert.Single(Candidates(Readings.Seen(60, 160).Sponsored(sponsors), Context()));
        ThemeCandidate plain = Assert.Single(Candidates(Readings.Seen(60, 160), Context()));

        Assert.Equal((60, ends, 160), (candidate.Place.Starts.TotalSeconds, candidate.Place.Ends.TotalSeconds, candidate.Place.SlotEnds.TotalSeconds));
        Assert.Equal(plain.Clues, candidate.Clues);
    }

    [Fact(DisplayName = "BR-CD-024: a candidate starts and ends with the adverts beside it and with the recording, as the rules' places do")]
    public void ACandidateKeepsToTheEdgesBesideIt()
    {
        Assert.Equal([(SegmentKind.Ending, 1600d, 1700.8)], Found(Readings.Seen(1600, 1700).Silent(1700.8, 1715.8, 1730.8)).Distinct());
        Assert.Equal([(Opening, 0d, 101.5)], Found(Readings.Seen(1.5, 101.5)));
    }

    private static (SegmentKind Kind, double Starts, double Ends)[] Found(SyntheticReadings readings)
        => Told([.. Candidates(readings, Context()).Select(candidate => candidate.Place)]);

    internal static IReadOnlyList<ThemeCandidate> Candidates(SyntheticReadings readings, SegmentContext context)
    {
        SegmentEvidence evidence = readings.Evidence();

        return ThemeCandidates.Find(evidence, Surroundings(evidence, context));
    }
}
