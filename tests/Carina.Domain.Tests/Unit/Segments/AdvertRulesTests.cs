using Carina.Domain.Programmes;
using Carina.Domain.Segments;

using static Carina.Domain.Tests.Unit.Segments.SyntheticCorners;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class AdvertRulesTests
{
    private const double Length = 1800;

    private const AdvertRule None = AdvertRule.None;

    private const AdvertRule Run = AdvertRule.Run;

    private const AdvertRule Alone = AdvertRule.Alone;

    private const AdvertRule WithoutTheLogo = AdvertRule.WithoutTheLogo;

    private const AdvertRule ShortBeside = AdvertRule.ShortBeside;

    private const AdvertRule Heard = AdvertRule.HeardElsewhere;

    private const AdvertRule ByTheEdge = AdvertRule.CutByTheEdge;

    private const AdvertRule BeforeTheProgramme = AdvertRule.BeforeTheProgramme;

    private const AdvertRule InTwoParts = AdvertRule.InTwoParts;

    private const AdvertRule WholeBreak = AdvertRule.BreakWithoutTheLogo;

    [Fact(DisplayName = "BR-CD-020: the numbers the rules go by belong to their version: whoever changes one raises the version, which has every recording kept detected again")]
    public void TheNumbersBelongToTheVersion()
    {
        TimeSpan[] lengths =
        [
            AdvertsByLength.CutFor, AdvertsByLength.LongestCut, AdvertsByLength.Tolerance, AdvertsByLength.SliverWithin,
            AdvertsByLength.AloneOffTheGrid, AdvertsByLength.AloneSilenceShortest, AdvertsByLength.AloneSilenceLongest,
            AdvertsByLength.SilenceBeforeAPreview, AdvertsByLength.SilenceAfterAPreview,
        ];
        TimeSpan[] besides =
        [
            AdvertRules.StationAnnouncement, AdvertRules.Announcement, AdvertRules.ShortTolerance, AdvertRules.ShortByPictureWithin, AdvertRules.SilenceOfItsOwn, AdvertRules.LongestCutByTheEdge,
            AdvertRules.ShortestLead, AdvertRules.EarliestAfterTheGuide, AdvertRules.UsuallyAfterTheGuide, AdvertRules.LatestAfterTheGuide,
            AdvertRules.ProgrammeAfterTheGuidesEnd, AdvertRules.MostOfAThemeInAdverts, CornerLogo.MostTakenForTheProgramme, AdvertRules.ShortPart,
            AdvertRules.LongestBreak, AdvertRules.LeastUndecidedInABreak,
        ];
        double[] logo =
        [
            CornerLogo.LeastInTheProgramme, CornerLogo.LeastOverAdverts, CornerLogo.InAdvertsUnseen, CornerLogo.LeastLikeness, CornerLogo.MostInTheProgrammeAround,
            CornerLogo.RarestInTheProgramme, CornerLogo.RarestInAdverts, CornerLogo.MostOften, CornerLogo.MostBelowTheSteadiest,
            LogoSeconds.GoneShare, LogoSeconds.DrawnAsUsual, LogoSeconds.MostAroundOverUsual, LogoSeconds.AwayFromTheCuts.TotalSeconds, CornerLogo.AwayFromTheEdges.TotalSeconds,
            CornerLogo.LeastLeftOfTheProgramme, AdvertRules.LeastGoneFromABreak, AdvertRules.LeastGoneFromAPartOfABreak,
        ];

        Assert.Equal(7, SegmentRules.Version);
        Assert.Equal([0.4, 5, 0.5, 2, 0.1, 0.9, 1.1, 2.5, 1.3], lengths.Select(length => length.TotalSeconds));
        Assert.Equal([5, 10, 0.06, 0.2, 0.2, 30.5, 1, -1.5, 1.7, 2.8, 3, 1, 60.5, 3, 300.5, 104.5], besides.Select(length => length.TotalSeconds));
        Assert.Equal([0.6, 0.3, 0.1, 0.3, 0.45, 0.02, 0.1, 0.98, 0.15, 0.85, 0.85, 0.2, 0.6, 1, 0.5, 0.7, 0.5], logo);
        Assert.Equal(
            [4, 8, 5, 20, 8, 2, 10],
            [AdvertsByLength.LongestSteps, AdvertRules.LongestWithoutTheLogoSteps, AdvertRules.LongestWithoutTheLogoInAnimeSteps, CornerLogo.FewestAdvertSeconds, CornerLogo.FewestBlocks, CornerLogo.BlocksAround, LogoSeconds.LongAsUsual]);
        Assert.Equal(0.9, AdvertRules.SureOfAdverts);
        Assert.Equal((0.5, 0.5, 80), (BoundaryCandidates.CorroboratedWithin.TotalSeconds, SegmentDetection.MostBreakShare, SegmentDetection.MostStretchesAnHour));
    }

    private static readonly SegmentContext Variety = Context(genres: [new ProgrammeGenre(5, 0)]);

    [Theory(DisplayName = "BR-CD-015: beside adverts, the stretch from their silence to another is with them when the logo is gone from it and it is a multiple of 15 seconds of up to two minutes, within half a second on either side")]
    [InlineData(75, true)]
    [InlineData(74.5, true)]
    [InlineData(74.4, false)]
    [InlineData(75.5, true)]
    [InlineData(75.6, false)]
    [InlineData(100, false)]
    [InlineData(105, true)]
    [InlineData(120.5, true)]
    public void AStretchWithoutTheLogoBesideAdvertsIsWithThem(double seconds, bool advert)
    {
        BoundaryCandidate[] after = [Edge(0), Cut(600), Cut(615), Cut(630), Cut(630 + seconds), Edge(Length)];
        BoundaryCandidate[] before = [Edge(0), Cut(600 - seconds), Cut(600), Cut(615), Cut(630), Edge(Length)];
        AdvertRule beside = advert ? WithoutTheLogo : None;

        Assert.Equal([None, Run, Run, beside, None], Rules(after, second => second is < 600 or >= 800, Variety));
        Assert.Equal([None, beside, Run, Run, None], Rules(before, second => second is < 400 or >= 630, Variety));
    }

    [Theory(DisplayName = "BR-CD-015: a stretch longer than two minutes beside adverts is with them only when it makes a break of the right length with them")]
    [InlineData(135, WholeBreak)]
    [InlineData(134.6, None)]
    public void ALongerStretchIsWithTheAdvertsAsOneBreak(double seconds, AdvertRule beside)
        => Assert.Equal(
            [None, Run, Run, beside, None],
            Rules([Edge(0), Cut(600), Cut(614.9), Cut(629.8), Cut(629.8 + seconds), Edge(Length)], second => second is < 600 or >= 800, Variety));

    [Theory(DisplayName = "BR-CD-015: the logo is gone from a stretch when it is not seen in at least 85% of the seconds between its two silences")]
    [InlineData(0, true)]
    [InlineData(11, true)]
    [InlineData(12, false)]
    [InlineData(75, false)]
    public void TheLogoIsGoneFromMostOfTheStretch(int seen, bool advert)
    {
        BoundaryCandidate[] candidates = [Edge(0), Cut(600), Cut(615), Cut(630), Cut(705), Edge(Length)];

        Assert.Equal([None, Run, Run, advert ? WithoutTheLogo : None, None], Rules(candidates, second => second < 600 || second >= 705 - seen, Variety));
    }

    [Fact(DisplayName = "BR-CD-014: a stretch as long as an advert through which the programme's logo stays as usual is the programme, and an advert beside it stands on its own")]
    public void AStretchTheLogoStaysThroughIsTheProgramme()
    {
        BoundaryCandidate[] alone = [Edge(0), Cut(300), Cut(360), Cut(420), Cut(900), Cut(930), Edge(Length)];
        BoundaryCandidate[] beside = [Edge(0), Cut(300), Cut(360), Cut(420), Cut(900), Cut(915), Cut(930.3), Edge(Length)];

        Assert.Equal([None, Run, Run, None, Alone, None], Rules(alone));
        Assert.Equal([None, Run, Run, None, None, None], Rules(alone, second => second is not (>= 300 and < 420)));
        Assert.Equal([None, Run, Run, None, Run, Run, None], Rules(beside));
        Assert.Equal([None, Run, Run, None, Alone, None, None], Rules(beside, second => second is not ((>= 300 and < 420) or (>= 900 and < 915))));
    }

    [Fact(DisplayName = "BR-CD-014: a stretch as long as an advert that stands alone is the programme when the logo's blocks are drawn through it, whatever else fills the corner, while of two in a row both are adverts")]
    public void AStretchThatStandsAloneWithTheLogoDrawnIsTheProgramme()
    {
        BoundaryCandidate[] alone = [Edge(0), Cut(300), Cut(360), Cut(420), Cut(900), Cut(930), Edge(Length)];
        BoundaryCandidate[] inARow = [Edge(0), Cut(300), Cut(360), Cut(420), Cut(900), Cut(915), Cut(930), Edge(Length)];

        Assert.Equal([None, Run, Run, None, None, None], Rules(alone, pictures: Busy(900, 930, _ => true)));
        Assert.Equal([None, Run, Run, None, Alone, None], Rules(alone, pictures: Busy(900, 930, second => second >= 906)));
        Assert.Equal([None, Run, Run, None, Run, Run, None], Rules(inARow, pictures: Busy(900, 930, _ => true)));
    }

    [Fact(DisplayName = "BR-CD-014: the next episode's preview is no advert, and the adverts after it are found from it as from an advert, while nothing before it is")]
    public void ThePreviewIsNoAdvert()
    {
        Assert.Equal([None, None, Run, Run, None], Rules([Edge(0), Cut(1690, 3), Cut(1705, 2), Cut(1720), Cut(1735), Edge(Length)]));
        Assert.Equal([None, None, ShortBeside, None], Rules([Edge(0), Cut(1690, 3), Cut(1705, 2), Cut(1710), Edge(Length)]));
        Assert.Equal([None, None, ByTheEdge], Rules([Edge(0), Cut(1765, 3), Cut(1780, 2), Edge(Length)]));
        Assert.Equal([None, None, None, None], Rules([Edge(0), Cut(1685), Cut(1690, 3), Cut(1705, 2), Edge(Length)]));
        Assert.Equal([None, None, None], Rules([Edge(0), Cut(20, 3), Cut(35, 2), Edge(Length)]));
        Assert.Equal([BeforeTheProgramme, BeforeTheProgramme, BeforeTheProgramme, None], Rules([Edge(0), Cut(20, 3), Cut(35, 2), Cut(61.7), Edge(Length)], context: Context(starts: 60)));
    }

    [Fact(DisplayName = "BR-CD-038: the next episode's preview is told as what the programme announces, and nothing before the programme starts is")]
    public void ThePreviewIsAnnounced()
    {
        Assert.Equal([(1690, 1705)], Announced([Edge(0), Cut(1690, 3), Cut(1705, 2), Cut(1720), Cut(1735), Edge(Length)], Context()));
        Assert.Empty(Announced([Edge(0), Cut(1690), Cut(1705), Cut(1720), Cut(1735), Edge(Length)], Context()));
        Assert.Empty(Announced([Edge(0), Cut(20, 3), Cut(35, 2), Cut(61.7), Edge(Length)], Context(starts: 60)));
    }

    [Fact(DisplayName = "BR-CD-015: silences inside the stretch change nothing, the nearest silence a multiple of 15 seconds away is taken, and what was taken takes the next in turn")]
    public void TheStretchIsTakenAcrossTheSilencesInsideIt()
    {
        BoundaryCandidate[] candidates = [Edge(0), Cut(600), Cut(615), Cut(630), Cut(637), Cut(660), Cut(668), Cut(690), Cut(698), Edge(Length)];

        Assert.Equal(
            [None, Run, Run, WithoutTheLogo, WithoutTheLogo, WithoutTheLogo, WithoutTheLogo, None, None],
            Rules(candidates, second => second is < 600 or >= 698, Variety));
        Assert.Equal(
            [None, Run, Run, WithoutTheLogo, WithoutTheLogo, None, None, None, None],
            Rules(candidates, second => second is < 600 or >= 660, Variety));
    }

    [Fact(DisplayName = "BR-CD-015: the next episode's preview is as long as an advert, so a longer stretch without the logo beside adverts is with them, however long the silences around it are")]
    public void ALongStretchBetweenLongSilencesIsNoPreview()
        => Assert.Equal(
            [None, Run, Run, WithoutTheLogo, None],
            Rules([Edge(0), Cut(600), Cut(615), Cut(630, 3), Cut(705, 2), Edge(Length)], second => second is < 600 or >= 705, Variety));

    [Fact(DisplayName = "BR-CD-015: a stretch of less than a minute without the logo is nothing away from adverts, and any is nothing where the recording has no logo to be gone")]
    public void WithoutAdvertsBesideOrALogoNothingIsDecided()
    {
        Assert.Equal([None, Run, Run, None, None, None], Rules([Edge(0), Cut(600), Cut(615), Cut(630), Cut(1000), Cut(1045.3), Edge(Length)], second => second is < 600 or (>= 630 and < 1000) or >= 1046, Variety));
        Assert.Equal([None, Run, Run, None, None], Rules([Edge(0), Cut(600), Cut(615), Cut(630), Cut(705), Edge(Length)], context: Variety));
    }

    [Theory(DisplayName = "BR-CD-015: in anime, and in a programme of no known genre, the stretch is no longer than 75 seconds, an opening of 90 seconds beside adverts hiding the logo too")]
    [InlineData(7, 0, 75, true)]
    [InlineData(7, 0, 90, false)]
    [InlineData(6, 2, 90, false)]
    [InlineData(6, 0, 90, true)]
    [InlineData(5, 0, 90, true)]
    [InlineData(null, 0, 75, true)]
    [InlineData(null, 0, 90, false)]
    public void InAnimeTheStretchIsShorterThanAnOpening(int? genre, int sort, double seconds, bool advert)
    {
        BoundaryCandidate[] candidates = [Edge(0), Cut(600), Cut(615), Cut(630), Cut(630 + seconds), Edge(Length)];
        SegmentContext context = Context(genres: genre is int kind ? [new ProgrammeGenre(1, 0), new ProgrammeGenre(kind, sort)] : []);

        Assert.Equal([None, Run, Run, advert ? WithoutTheLogo : None, None], Rules(candidates, second => second is < 600 or >= 800, context));
    }

    [Theory(DisplayName = "BR-CD-031: away from other adverts too, what lies between two silences of the programme with the logo gone is a break when it is a multiple of 15 seconds of up to five minutes, within half a second on either side")]
    [InlineData(100, false)]
    [InlineData(105.5, true)]
    [InlineData(119.4, false)]
    [InlineData(119.5, true)]
    [InlineData(120.5, true)]
    [InlineData(120.6, false)]
    [InlineData(195, true)]
    [InlineData(300.5, true)]
    [InlineData(300.6, false)]
    [InlineData(315, false)]
    public void ALongStretchWithoutTheLogoIsABreak(double seconds, bool advert)
        => Assert.Equal([.. AfterAPod, advert ? WholeBreak : None, None], RulesAfterAPod([Cut(900), Cut(900 + seconds)], second => second is < 900 or >= 1220));

    [Theory(DisplayName = "BR-CD-031: a break is measured from the ends of its silences as well as from their middles")]
    [InlineData(1.6, 1, true)]
    [InlineData(1.6, 1.3, false)]
    public void ABreakIsMeasuredFromTheEndsOfItsSilencesToo(double first, double last, bool advert)
        => Assert.Equal([.. AfterAPod, advert ? WholeBreak : None, None], RulesAfterAPod([Cut(900, first), Cut(1020.7, last)], second => second is < 900 or >= 1020));

    [Theory(DisplayName = "BR-CD-012, BR-CD-031: breaks of long adverts only do not keep the logo they hide from being learned, though they take almost half of the programme, unless their silences are too long to end an advert")]
    [InlineData(0.5, true)]
    [InlineData(5, true)]
    [InlineData(5.1, false)]
    public void BreaksOfLongAdvertsDoNotHideTheLogo(double lasting, bool advert)
    {
        double[] breaks = [400, 600, 800, 1000, 1200, 1400];
        BoundaryCandidate[] candidates = [.. breaks.SelectMany(at => new[] { Cut(at, lasting), Cut(at + 57), Cut(at + 120, lasting) }), Cut(1600), Cut(1720)];
        AdvertRule rule = advert ? WholeBreak : None;

        Assert.Equal(
            [.. AfterAPod, .. breaks.SelectMany(_ => new[] { rule, rule, None }), rule, None],
            RulesAfterAPod(candidates, second => second < 400 || second % 200 >= 120));
    }

    [Theory(DisplayName = "BR-CD-012: while the logo is learned, what lies between two silences may be adverts when it is as long as the longest advert, and is the programme when it is longer")]
    [InlineData(120, false)]
    [InlineData(135, true)]
    public void WhatIsLongerThanTheLongestAdvertShowsTheLogo(int apart, bool learned)
    {
        BoundaryCandidate[] candidates = [.. Enumerable.Range(0, 6).Select(part => Cut(400 + (part * apart))), Cut(1400), Cut(1457), Cut(1520)];
        bool Shows(int second) => (second >= 400 && second < 400 + (5 * apart)) || (second is < 1400 or >= 1520 && second % 20 < 9);
        AdvertRule rule = learned ? WholeBreak : None;

        Assert.Equal([.. AfterAPod, None, None, None, None, None, None, rule, rule, None], RulesAfterAPod(candidates, Shows));
    }

    [Fact(DisplayName = "BR-CD-031: the adverts decided by the other rules belong to the break they lie in, whose length is that of the whole")]
    public void WhatIsDecidedInTheBreakBelongsToIt()
    {
        BoundaryCandidate[] candidates = [Cut(900), Cut(1008), Cut(1020), Cut(1035), Cut(1050), Cut(1080)];
        bool Shows(int second) => second is < 900 or (>= 930 and < 938) or (>= 942 and < 950) or (>= 954 and < 962) or >= 1080;

        Assert.Equal([.. AfterAPod, WholeBreak, WholeBreak, Run, Run, Run, None], RulesAfterAPod(candidates, Shows));
        Assert.Equal([.. AfterAPod, None, None, Run, Run, Run, None], RulesAfterAPod([Cut(901), .. candidates.Skip(1)], Shows));
    }

    [Fact(DisplayName = "BR-CD-031: the adverts decided by the other rules do not part the break they lie in, though they write at the logo's place")]
    public void WhatIsDecidedDoesNotPartTheBreak()
    {
        BoundaryCandidate[] candidates = [Cut(900), Cut(957), Cut(972), Cut(987), Cut(1002), Cut(1065)];
        bool Shows(int second) => second is < 900 or >= 1065 || (second is >= 987 and < 1002 && second % 4 > 0);

        Assert.Equal([.. AfterAPod, WholeBreak, Run, Run, Run, WholeBreak, None], RulesAfterAPod(candidates, Shows));
    }

    [Fact(DisplayName = "BR-CD-031: the next episode's preview does not part the break it lies in, though the logo is not gone from half of it, and it is no advert")]
    public void ThePreviewDoesNotPartTheBreak()
    {
        BoundaryCandidate[] candidates = [Cut(900), Cut(1006, 3), Cut(1021, 2), Cut(1036), Cut(1051), Cut(1065)];

        Assert.Equal([.. AfterAPod, WholeBreak, None, Run, Run, WholeBreak, None], RulesAfterAPod(candidates, second => second is < 900 or (>= 1006 and < 1015) or >= 1065));
    }

    [Theory(DisplayName = "BR-CD-031: an opening or an ending of 90 seconds or less that hides the logo is no break")]
    [InlineData(60.4, false)]
    [InlineData(75, false)]
    [InlineData(90, false)]
    [InlineData(90.5, false)]
    [InlineData(105, true)]
    public void WhatIsAsLongAsAnOpeningIsNoBreak(double seconds, bool advert)
        => Assert.Equal([.. AfterAPod, advert ? WholeBreak : None, None], RulesAfterAPod([Cut(900), Cut(900 + seconds)], second => second < 900 || second >= 900 + seconds));

    [Theory(DisplayName = "BR-CD-031: no rule but this one has decided more of the break than an opening or an ending lasts, so neither of them is taken with the adverts beside it, nor is a preview or a title")]
    [InlineData(104.5, true)]
    [InlineData(104.4, false)]
    public void MoreOfTheBreakThanAnOpeningLastsIsUndecided(double seconds, bool advert)
    {
        BoundaryCandidate[] candidates = [Cut(900), Cut(915.15), Cut(930.3), Cut(961), Cut(930.3 + seconds)];
        AdvertRule beside = advert ? WholeBreak : None;

        Assert.Equal([.. AfterAPod, Run, Run, beside, beside, None], RulesAfterAPod(candidates, second => second is < 900 or (>= 940 and < 948) or (>= 970 and < 976) or (>= 990 and < 996) or >= 1034));
    }

    [Theory(DisplayName = "BR-CD-031: the logo is gone from at least 70% of the seconds of the break, as an advert may draw something at its place")]
    [InlineData(35, true)]
    [InlineData(36, false)]
    public void TheLogoIsGoneFromMostOfTheBreak(int seen, bool advert)
        => Assert.Equal([.. AfterAPod, advert ? WholeBreak : None, None], RulesAfterAPod([Cut(900), Cut(1020)], second => second is < 900 or >= 1020 || ((second - 901) % 3 is 0 && second < 901 + (3 * seen))));

    [Theory(DisplayName = "BR-CD-031: a part of the break between two silences is one from which the logo is gone at least half of the time")]
    [InlineData(9, true)]
    [InlineData(10, false)]
    public void TheLogoIsGoneFromHalfOfEveryPartOfTheBreak(int seen, bool advert)
    {
        AdvertRule taken = advert ? WholeBreak : None;

        Assert.Equal([.. AfterAPod, taken, taken, None], RulesAfterAPod([Cut(900), Cut(1000), Cut(1020)], second => second is < 900 or >= 1020 || (second > 1000 && (second - 1001) % 2 is 0 && second < 1001 + (2 * seen))));
    }

    [Theory(DisplayName = "BR-CD-031: a part in which the logo stays as usual for ten seconds in a row is the programme, though it is gone from the rest of the part")]
    [InlineData(8, true)]
    [InlineData(10, false)]
    public void TenSecondsOfTheLogoKeepAPartTheProgramme(int seen, bool advert)
        => Assert.Equal(
            [.. AfterAPod, advert ? WholeBreak : None, None],
            RulesAfterAPod([Cut(900), Cut(1020)], second => second is < 900 or >= 1020 || (second >= 950 && second < 950 + seen)));

    [Fact(DisplayName = "BR-CD-031: the programme in which the logo comes back late is neither a break nor a part of the one before it")]
    public void WhereTheLogoComesBackIsNoPartOfTheBreak()
    {
        Assert.Equal([.. AfterAPod, WholeBreak, None, None], RulesAfterAPod([Cut(900), Cut(1020), Cut(1095)], second => second is < 900 or >= 1075));
        Assert.Equal([.. AfterAPod, None, None], RulesAfterAPod([Cut(900), Cut(1035)], second => second is < 900 or >= 997));
    }

    [Theory(DisplayName = "BR-CD-031: two silences up to two seconds apart part no break, whatever the corner shows between them")]
    [InlineData(1, true)]
    [InlineData(2, true)]
    [InlineData(2.1, false)]
    public void ASliverPartsNoBreak(double apart, bool advert)
    {
        AdvertRule taken = advert ? WholeBreak : None;

        Assert.Equal([.. AfterAPod, taken, taken, taken, None], RulesAfterAPod([Cut(900), Cut(970), Cut(970 + apart), Cut(1020)], second => second is < 900 or 971 or >= 1020));
    }

    [Fact(DisplayName = "BR-CD-031: two silences close to each other where the programme meets the break are parted by the programme, so the break starts at the later and ends at the earlier")]
    public void ASliverBesideTheProgrammeIsNoPartOfTheBreak()
        => Assert.Equal([.. AfterAPod, None, WholeBreak, None, None], RulesAfterAPod([Cut(899), Cut(900), Cut(1020), Cut(1021)], second => second is < 900 or >= 1020));

    [Fact(DisplayName = "BR-CD-031: the logo is there before the break and after it, so nothing at the start or the end of the programme is taken")]
    public void TheLogoIsThereBeforeTheBreakAndAfterIt()
    {
        Assert.Equal([None, .. AfterAPod], Rules([Edge(0), Cut(120), .. Pod, Edge(Length)], Around(second => second >= 120), Variety));
        Assert.Equal(
            [BeforeTheProgramme, None, .. AfterAPod],
            Rules([Edge(0), Cut(21.7), Cut(141.7), .. Pod, Edge(Length)], Around(second => second >= 142), Context(starts: 20, genres: [new ProgrammeGenre(5, 0)])));
        Assert.Equal(
            [BeforeTheProgramme, None, None, .. AfterAPod],
            Rules([Edge(0), Cut(21.7), Cut(31.7), Cut(151.7), .. Pod, Edge(Length)], Around(second => second is < 21 or >= 152), Context(starts: 20, genres: [new ProgrammeGenre(5, 0)])));
        Assert.Equal([.. AfterAPod, None], RulesAfterAPod([Cut(1680)], second => second < 1680));
        Assert.Equal([.. AfterAPod, None, None], RulesAfterAPod([Cut(1560), Cut(1680)], second => second < 1560));
    }

    [Theory(DisplayName = "BR-CD-031: in anime, and in a programme of no known genre, an opening may be all that hides the logo, so nothing is taken")]
    [InlineData(7, 0, false)]
    [InlineData(6, 2, false)]
    [InlineData(null, 0, false)]
    [InlineData(6, 0, true)]
    [InlineData(3, 0, true)]
    public void InAnimeNoBreakIsTaken(int? genre, int sort, bool advert)
        => Assert.Equal(
            [.. AfterAPod, advert ? WholeBreak : None, None],
            Rules([Edge(0), .. Pod, Cut(900), Cut(1020), Edge(Length)], Around(second => second is < 900 or >= 1020), Context(genres: genre is int kind ? [new ProgrammeGenre(kind, sort)] : [])));

    [Fact(DisplayName = "BR-CD-031: nothing is taken where the logo was not compared with adverts, a programme without adverts hiding its logo for reasons of its own")]
    public void WithoutAdvertsToCompareWithNoBreakIsTaken()
        => Assert.Equal([None, None, None], Rules([Edge(0), Cut(900), Cut(1020), Edge(Length)], second => second is < 900 or >= 1020, Variety));

    [Fact(DisplayName = "BR-CD-031: a sponsors' screen and a known opening are the programme, and the break beside them is taken without them")]
    public void WhatIsTheProgrammePartsTheBreak()
    {
        BoundaryCandidate[] candidates = [Cut(885), Cut(900), Cut(1020), Cut(1110)];
        bool Shows(int second) => second is < 885 or >= 1110;
        CatalogHeard[] opening = [Sound(1020, 1110, SegmentKind.Opening, 0.8)];

        Assert.Equal([.. AfterAPod, None, WholeBreak, None, None], RulesAfterAPod(candidates, Shows, opening, Sponsors(885, 900)));
        Assert.Equal([.. AfterAPod, Alone, WithoutTheLogo, None, None], RulesAfterAPod(candidates, Shows, opening));
        Assert.Equal([.. AfterAPod, None, WholeBreak, WholeBreak, None], RulesAfterAPod(candidates, Shows, pictures: Sponsors(885, 900)));
    }

    [Fact(DisplayName = "BR-CD-031: the next episode's preview after the break is no advert")]
    public void ThePreviewAfterTheBreakIsNoAdvert()
        => Assert.Equal([.. AfterAPod, WholeBreak, None, None], RulesAfterAPod([Cut(900), Cut(1020, 3), Cut(1035, 2)], second => second is < 900 or >= 1035));

    [Fact(DisplayName = "BR-CD-031: what lies beside the break is taken as beside any adverts")]
    public void WhatLiesBesideTheBreakIsWithIt()
        => Assert.Equal([.. AfterAPod, WholeBreak, ShortBeside, None], RulesAfterAPod([Cut(900), Cut(1020), Cut(1025)], second => second is < 900 or >= 1020));

    [Fact(DisplayName = "BR-CD-015: the nearest silence a multiple of 15 seconds away with the logo gone is taken, not a farther one the logo comes back before")]
    public void TheNearestOfTheSilencesThatFitIsTaken()
        => Assert.Equal(
            [None, Run, Run, WithoutTheLogo, WithoutTheLogo, None, None, None],
            Rules([Edge(0), Cut(600), Cut(615), Cut(630), Cut(637), Cut(644.7), Cut(667), Cut(689.9), Edge(Length)], second => second is < 600 or >= 682, Variety));

    [Fact(DisplayName = "BR-CD-015: nothing farther is asked once the nearest silence that fits is refused, a sponsors' screen lying before it")]
    public void NothingBehindWhatIsRefusedIsTaken()
    {
        BoundaryCandidate[] candidates = [Edge(0), Cut(600), Cut(615), Cut(630), Cut(632), Cut(645), Cut(690.4), Edge(Length)];
        bool Shows(int second) => second is < 600 or >= 690;

        Assert.Equal([None, Run, Run, WithoutTheLogo, WithoutTheLogo, WithoutTheLogo, None], Rules(candidates, Shows, Variety));
        Assert.Equal([None, Run, Run, None, None, None, None], Rules(candidates, Shows, Variety, Sponsors(630, 645)));
    }

    [Theory(DisplayName = "BR-CD-015: a stretch whose sound is a known opening or ending is not taken for adverts, and one known as an advert or a fixed part of the programme changes nothing")]
    [InlineData(SegmentKind.Opening, false)]
    [InlineData(SegmentKind.Ending, false)]
    [InlineData(SegmentKind.Programme, true)]
    public void AKnownOpeningIsNotTaken(SegmentKind heardAs, bool advert)
    {
        BoundaryCandidate[] candidates = [Edge(0), Cut(600), Cut(615), Cut(630), Cut(637), Cut(705), Edge(Length)];
        SegmentContext context = Context(genres: [new ProgrammeGenre(5, 0)], catalog: [Sound(637, 705, heardAs, 0.8)]);
        AdvertRule beside = advert ? WithoutTheLogo : None;

        Assert.Equal([None, Run, Run, beside, beside, None], Rules(candidates, second => second is < 600 or >= 800, context));
    }

    [Theory(DisplayName = "BR-CD-015: a known opening of which more than a second was decided to be adverts is taken for none, whatever lies in the digital silence the two share left out")]
    [InlineData(629, 0.5, false)]
    [InlineData(628.9, 0.5, true)]
    [InlineData(628.9, 2.4, false)]
    [InlineData(628.75, 2.4, false)]
    [InlineData(628.7, 2.4, true)]
    public void AnOpeningInsideAdvertsIsNone(double starts, double lasting, bool advert)
    {
        BoundaryCandidate[] candidates = [Edge(0), Cut(600), Cut(615), Cut(630, lasting), Cut(705), Edge(Length)];
        SegmentContext context = Context(genres: [new ProgrammeGenre(5, 0)], catalog: [Sound(starts, 700, SegmentKind.Opening, 0.8)]);

        Assert.Equal([None, Run, Run, advert ? WithoutTheLogo : None, None], Rules(candidates, second => second is < 600 or >= 800, context));
    }

    [Theory(DisplayName = "BR-CD-015: a known ending of which more than a second was decided to be adverts is taken for none, whatever lies in the digital silence the two share left out")]
    [InlineData(601, 0.5, false)]
    [InlineData(601.1, 0.5, true)]
    [InlineData(601.1, 2.4, false)]
    [InlineData(601.25, 2.4, false)]
    [InlineData(601.3, 2.4, true)]
    public void AnEndingInsideAdvertsIsNone(double ends, double lasting, bool advert)
    {
        BoundaryCandidate[] candidates = [Edge(0), Cut(525), Cut(600, lasting), Cut(615), Cut(630), Edge(Length)];
        SegmentContext context = Context(genres: [new ProgrammeGenre(5, 0)], catalog: [Sound(530, ends, SegmentKind.Ending, 0.8)]);

        Assert.Equal([None, advert ? WithoutTheLogo : None, Run, Run, None], Rules(candidates, second => second is < 430 or >= 630, context));
    }

    [Theory(DisplayName = "BR-CD-014: a silence of more than five seconds ends no advert, whichever rule asks")]
    [InlineData(5, true)]
    [InlineData(5.1, false)]
    public void ALongSilenceEndsNoAdvert(double lasting, bool advert)
    {
        BoundaryCandidate[] without = [Edge(0), Cut(600), Cut(615), Cut(630), Cut(705, lasting), Edge(Length)];
        BoundaryCandidate[] shortly = [Edge(0), Cut(600), Cut(615), Cut(630), Cut(640, lasting), Edge(Length)];
        BoundaryCandidate[] before = [Edge(0), Cut(61.7, lasting), Edge(Length)];

        Assert.Equal([None, Run, Run, advert ? WithoutTheLogo : None, None], Rules(without, second => second is < 600 or >= 800, Variety));
        Assert.Equal([None, Run, Run, advert ? ShortBeside : None, None], Rules(shortly));
        Assert.Equal([advert ? BeforeTheProgramme : None, None], Rules(before, context: Context(starts: 60)));
        Assert.Equal([.. AfterAPod, advert ? WholeBreak : None, None], RulesAfterAPod([Cut(900), Cut(1020, lasting)], second => second is < 900 or >= 1020));
        Assert.Equal([.. AfterAPod, advert ? WholeBreak : None, None], RulesAfterAPod([Cut(900, lasting), Cut(1020)], second => second is < 900 or >= 1020));
    }

    [Fact(DisplayName = "BR-CD-031: a silence that stands for lost sound ends no break")]
    public void NoBreakEndsWhereTheSoundWasLost()
    {
        BoundaryCandidate kept = Cut(1020);
        BoundaryCandidate lost = kept with { Cut = kept.Cut! with { StandsForLostSound = true } };

        Assert.Equal([.. AfterAPod, WholeBreak, None], RulesAfterAPod([Cut(900), kept], second => second is < 900 or >= 1020));
        Assert.Equal([.. AfterAPod, None, None], RulesAfterAPod([Cut(900), lost], second => second is < 900 or >= 1020));
    }

    [Theory(DisplayName = "BR-CD-016: the recording before its programme starts is not the programme, which starts at the silence nearest to 1.7 seconds after the guide's start, from 1.5 seconds before the guide's start to 2.8 seconds after it")]
    [InlineData(58.4, false)]
    [InlineData(58.5, true)]
    [InlineData(61.7, true)]
    [InlineData(62.8, true)]
    [InlineData(62.9, false)]
    public void TheRecordingBeforeTheProgrammeIsNotTheProgramme(double first, bool starts)
    {
        AdvertRule before = starts ? BeforeTheProgramme : None;

        Assert.Equal([before, before, None], Rules([Edge(0), Cut(40), Cut(first), Edge(Length)], context: Context(starts: 60)));
    }

    [Fact(DisplayName = "BR-CD-016: of several silences around the guide's start the programme starts at the one nearest to 1.7 seconds after it")]
    public void TheProgrammeStartsAtTheNearestSilence()
    {
        Assert.Equal(
            [BeforeTheProgramme, BeforeTheProgramme, None, None],
            Rules([Edge(0), Cut(59.2), Cut(61.4), Cut(62.7), Edge(Length)], context: Context(starts: 60)));
    }

    [Theory(DisplayName = "BR-CD-016: with no silence by the guide's start, the programme starts at a pause, where the sound falls to -70 dBFS for 0.4 to 5 seconds and the picture changes")]
    [InlineData(SyntheticReadings.Hushed, 0.4, 8, true)]
    [InlineData(SyntheticReadings.Hushed, 0.36, 8, false)]
    [InlineData(SyntheticReadings.Hushed, 5, 8, true)]
    [InlineData(SyntheticReadings.Hushed, 5.1, 8, false)]
    [InlineData((byte)(SyntheticReadings.Hushed - 1), 1, 8, false)]
    [InlineData(SyntheticReadings.Hushed, 1, 7, false)]
    public void WithoutASilenceTheProgrammeStartsAtAPause(byte level, double lasting, int change, bool starts)
    {
        Assert.Equal(
            [starts ? BeforeTheProgramme : None, None],
            Rules([Edge(0), Shallow(61.7), Edge(Length)], context: Context(starts: 60), pictures: readings => readings.QuietAround(61.7, lasting, level).Cut(61.7, change / 255.0)));
    }

    [Theory(DisplayName = "BR-CD-016: a pause starts the programme from 1.5 seconds before the guide's start to 2.8 seconds after it, as a silence does")]
    [InlineData(58.4, false)]
    [InlineData(58.5, true)]
    [InlineData(62.8, true)]
    [InlineData(62.9, false)]
    public void APauseStartsTheProgrammeWhereASilenceWould(double at, bool starts)
    {
        AdvertRule before = starts ? BeforeTheProgramme : None;

        Assert.Equal([before, None], Rules([Edge(0), Shallow(at), Edge(Length)], context: Context(starts: 60), pictures: Pauses(at)));
    }

    [Fact(DisplayName = "BR-CD-016: of several pauses around the guide's start the programme starts at the one nearest to 1.7 seconds after it, and at a silence rather than at any of them")]
    public void ASilenceComesBeforeAPause()
    {
        Assert.Equal(
            [BeforeTheProgramme, BeforeTheProgramme, None, None],
            Rules([Edge(0), Shallow(59.2), Shallow(61.4), Shallow(62.7), Edge(Length)], context: Context(starts: 60), pictures: Pauses(59.2, 61.4, 62.7)));
        Assert.Equal(
            [BeforeTheProgramme, None, None],
            Rules([Edge(0), Cut(58.9), Shallow(61.7), Edge(Length)], context: Context(starts: 60), pictures: Pauses(61.7)));
    }

    [Fact(DisplayName = "BR-CD-016: a pause starts no programme where the sound was lost, nor away from where the recording may part")]
    public void APauseWithoutSoundOrWithoutABoundaryStartsNothing()
    {
        Assert.Equal(
            [None, None],
            Rules([Edge(0), Shallow(61.7), Edge(Length)], context: Context(starts: 60), pictures: readings => Pauses(61.7)(readings).Unseen(61.6, 61.8)));
        Assert.Equal([None, None], Rules([Edge(0), Shallow(60.9), Edge(Length)], context: Context(starts: 60), pictures: Pauses(61.7)));
        Assert.Equal([None, None], Rules([Edge(0), Shallow(62.5), Edge(Length)], context: Context(starts: 60), pictures: Pauses(61.7)));
    }

    [Fact(DisplayName = "BR-CD-016: with no start by the guide, a start less than a second into the recording, or no silence there, nothing is before the programme")]
    public void WithoutAStartNothingIsBeforeTheProgramme()
    {
        Assert.Equal([None, None], Rules([Edge(0), Cut(61.7), Edge(Length)]));
        Assert.Equal([None, None], Rules([Edge(0), Cut(2.6), Edge(Length)], context: Context(starts: 0.9)));
        Assert.Equal([BeforeTheProgramme, None], Rules([Edge(0), Cut(2.7), Edge(Length)], context: Context(starts: 1)));
        Assert.Equal([None, None], Rules([Edge(0), Shallow(61.7), Edge(Length)], context: Context(starts: 60)));
    }

    [Fact(DisplayName = "BR-CD-016: the programme never starts at the recording's end, though a silence by the guide's start lies there")]
    public void TheProgrammeNeverStartsAtTheRecordingsEnd()
    {
        BoundaryCandidate end = Edge(62) with { Cues = BoundaryCue.RecordingEdge | BoundaryCue.AdvertCut, Cut = new AdvertCut(Seconds(61.5), Seconds(0.8)) };
        SegmentEvidence evidence = new SyntheticReadings(62).Evidence();

        Assert.Null(AdvertRules.Of([Edge(0), end], evidence, Context(starts: 60)).ProgrammeFrom);
        Assert.Equal(Seconds(58.6), AdvertRules.Of([Edge(0), Cut(58.6), end], evidence, Context(starts: 60)).ProgrammeFrom);
    }

    [Fact(DisplayName = "BR-CD-016: adverts before the programme stay adverts, and the programme's first stretches are not taken along with what is before them")]
    public void NothingIsTakenAlongWithWhatIsBeforeTheProgramme()
    {
        Assert.Equal(
            [BeforeTheProgramme, Run, Run, BeforeTheProgramme, None, None],
            Rules([Edge(0), Cut(16), Cut(31), Cut(46), Cut(61.7), Cut(66.7), Edge(Length)], context: Context(starts: 60)));
        Assert.Equal(
            [BeforeTheProgramme, None, None],
            Rules([Edge(0), Cut(61.7), Cut(136.7), Edge(Length)], second => second >= 137, Context(starts: 60, genres: [new ProgrammeGenre(5, 0)])));
    }

    [Fact(DisplayName = "BR-CD-016: adverts that end where the programme starts take nothing of the programme with them, neither a short stretch nor one without the logo nor what is left of the recording")]
    public void AdvertsBeforeTheProgrammeTakeNothingOfIt()
    {
        SegmentContext variety = Context(starts: 60, genres: [new ProgrammeGenre(5, 0)]);

        Assert.Equal(
            [BeforeTheProgramme, Run, Run, None, None],
            Rules([Edge(0), Cut(31.7), Cut(46.7), Cut(61.7), Cut(66.7), Edge(Length)], context: variety));
        Assert.Equal(
            [BeforeTheProgramme, Run, Run, None, None],
            Rules([Edge(0), Cut(31.7), Cut(46.7), Cut(61.7), Cut(136.7), Edge(Length)], second => second >= 137, variety));
        Assert.Equal(
            [BeforeTheProgramme, Run, Run, None],
            Rules([Edge(0), Cut(31.7), Cut(46.7), Cut(61.7), Edge(90)], context: variety));
    }

    [Fact(DisplayName = "BR-CD-016: where the programme starts is told only when it starts inside the recording at a silence by the guide")]
    public void WhereTheProgrammeStartsIsTold()
    {
        BoundaryCandidate[] candidates = [Edge(0), Cut(40), Cut(61.7), Edge(Length)];
        SegmentEvidence evidence = new SyntheticReadings(Length).Evidence();

        Assert.Equal(Seconds(61.7), AdvertRules.Of(candidates, evidence, Context(starts: 60)).ProgrammeFrom);
        Assert.Null(AdvertRules.Of(candidates, evidence, Context(starts: 80)).ProgrammeFrom);
        Assert.Null(AdvertRules.Of(candidates, evidence, Context()).ProgrammeFrom);
    }

    [Fact(DisplayName = "BR-CD-012: the programme's logo is learned between where it starts and three seconds after the guide's end")]
    public void TheLogoIsLearnedInTheProgrammeAlone()
    {
        BoundaryCandidate[] candidates = [Edge(0), Cut(301.7), Cut(600), Cut(615), Cut(630), Cut(705), Edge(Length)];
        bool Shows(int second) => second is (>= 302 and < 600) or (>= 705 and < 900);

        Assert.Equal(
            [BeforeTheProgramme, None, Run, Run, WithoutTheLogo, None],
            Rules(candidates, Shows, Context(starts: 300, ends: 897, genres: [new ProgrammeGenre(5, 0)])));
        Assert.Equal(
            [BeforeTheProgramme, None, Run, Run, None, None],
            Rules(candidates, Shows, Context(starts: 300, genres: [new ProgrammeGenre(5, 0)])));
    }

    [Theory(DisplayName = "BR-CD-012: a part of the programme as long as an advert beside the only adverts keeps no logo from being learned, and stays the programme")]
    [InlineData(15)]
    [InlineData(30)]
    [InlineData(45)]
    [InlineData(60)]
    public void APartOfTheProgrammeBesideTheOnlyAdvertsStaysTheProgramme(double seconds)
    {
        BoundaryCandidate[] candidates = [Edge(0), Cut(600), Cut(615), Cut(630), Cut(630 + seconds), Edge(Length)];

        Assert.Equal([None, Run, Run, None, None], Rules(candidates, second => second is not (>= 600 and < 630)));
        Assert.Equal([None, None, Run, Run, None], Rules([Edge(0), Cut(600 - seconds), Cut(600), Cut(615), Cut(630), Edge(Length)], second => second is not (>= 600 and < 630)));
    }

    [Fact(DisplayName = "BR-CD-012: what the logo stays through stays the programme, though the logo cannot be read for a moment in the parts beside it, and though real adverts elsewhere begin with a part of the programme")]
    public void WhatTheLogoStaysThroughStaysTheProgramme()
    {
        BoundaryCandidate[] parted = [Edge(0), Cut(300), Cut(315), Cut(330), Cut(345), Cut(360), Edge(Length)];
        BoundaryCandidate[] held = [Edge(0), Cut(300), Cut(360), Cut(900), Cut(915), Cut(930), Cut(945), Cut(960), Cut(975), Edge(Length)];

        Assert.Equal([None, None, None, Run, Run, None], Rules(parted, second => second is not ((>= 335 and < 338) or (>= 350 and < 353))));
        Assert.Equal([None, None, None, None, Run, Run, Run, Run, None], Rules(held, second => second is not (>= 915 and < 975)));
    }

    [Theory(DisplayName = "BR-CD-012: a run of adverts is parted at its digital silences only, not where the picture changes or the sound is merely low, so an advert that shows something in the corner for a part of its time stays an advert, and no logo is learned while that is on for too long")]
    [InlineData(false)]
    [InlineData(true)]
    public void ARunIsPartedAtItsSilencesOnly(bool low)
    {
        BoundaryCandidate[] candidates = [Edge(0), Cut(600), low ? Shallow(606) : Plain(606), Cut(630), Cut(645), Cut(660), Cut(735), Edge(Length)];

        Assert.Equal([None, Run, Run, Run, Run, WithoutTheLogo, None], Rules(candidates, second => second is not (>= 600 and < 735)));
        Assert.Equal([None, Run, Run, Run, Run, None, None], Rules(candidates, second => second is not ((>= 600 and < 606) or (>= 630 and < 634) or (>= 645 and < 649) or (>= 660 and < 735))));
    }

    [Theory(DisplayName = "BR-CD-012: the next episode's preview counts as an advert while the logo is learned, so what is drawn through most of it is no logo")]
    [InlineData(600, true)]
    [InlineData(612, false)]
    public void ThePreviewCountsAsAnAdvertWhileTheLogoIsLearned(int shownUntil, bool learned)
        => Assert.Equal(
            [None, None, Run, learned ? WithoutTheLogo : None, None],
            Rules([Edge(0), Cut(585, 3), Cut(600, 2), Cut(615), Cut(690), Edge(Length)], second => second < 597 || (second >= 600 && second < shownUntil) || second >= 690, Variety));

    [Fact(DisplayName = "BR-CD-012: still pictures every 5 seconds count as no advert while the logo is learned, so it is learned though it is drawn through most of them")]
    public void StillPicturesCountAsNoAdvertWhileTheLogoIsLearned()
    {
        BoundaryCandidate[] candidates = [Edge(0), Cut(525), Cut(600), Cut(615), Cut(630), Edge(Length)];
        bool Shows(int second) => second is < 525 or (>= 604 and < 627) or >= 630;

        Assert.Equal([None, WithoutTheLogo, Alone, None, None], Rules(candidates, Shows, Variety, Sponsors(615, 630)));
        Assert.Equal([None, None, Run, Run, None], Rules(candidates, Shows, Variety));
    }

    [Theory(DisplayName = "BR-CD-017: a stretch of 10 seconds the programme's logo stays through is the programme's own announcement, while one of 5 seconds is the station's, which leaves the logo on")]
    [InlineData(5, false, true)]
    [InlineData(5, true, true)]
    [InlineData(10, false, true)]
    [InlineData(10, true, false)]
    public void TenSecondsWithTheLogoOnAreTheProgramme(double seconds, bool stays, bool advert)
    {
        BoundaryCandidate[] after = [Edge(0), Cut(600), Cut(615), Cut(630), Cut(630 + seconds), Edge(Length)];
        BoundaryCandidate[] before = [Edge(0), Cut(600 - seconds), Cut(600), Cut(615), Cut(630), Edge(Length)];
        AdvertRule beside = advert ? ShortBeside : None;

        Assert.Equal([None, Run, Run, beside, None], Rules(after, second => second < 600 || second >= (stays ? 630 : 630 + seconds)));
        Assert.Equal([None, beside, Run, Run, None], Rules(before, second => second < (stays ? 600 : 600 - seconds) || second >= 630));
    }

    [Theory(DisplayName = "BR-CD-017: a stretch of 10 seconds whose pictures stand still, whenever one follows another, is a sponsors' screen or a card of the programme: no more than a tenth of its frames move, half a second from either silence")]
    [InlineData(5, 0, true)]
    [InlineData(10, 0, false)]
    [InlineData(10, 9, false)]
    [InlineData(10, 10, true)]
    public void TenSecondsOfStillPicturesAreTheProgramme(double seconds, int moving, bool advert)
    {
        AdvertRule beside = advert ? ShortBeside : None;

        Assert.Equal([None, Run, Run, beside, None], Rules([Edge(0), Cut(600), Cut(615), Cut(630), Cut(630 + seconds), Edge(Length)], pictures: Standing(630, 630 + seconds, moving)));
        Assert.Equal([None, beside, Run, Run, None], Rules([Edge(0), Cut(600 - seconds), Cut(600), Cut(615), Cut(630), Edge(Length)], pictures: Standing(600 - seconds, 600, moving)));
        Assert.Equal(
            [None, Run, Run, beside, Run, Run, None],
            Rules([Edge(0), Cut(600), Cut(615), Cut(630), Cut(630 + seconds), Cut(645 + seconds), Cut(660 + seconds), Edge(Length)], pictures: Standing(630, 630 + seconds, moving)));
    }

    [Theory(DisplayName = "BR-CD-015, BR-CD-018, BR-CD-031: what holds 10 seconds of still pictures between two silences, within half a second, is the programme, though the logo is gone from it")]
    [InlineData(10, 0, false)]
    [InlineData(10, 40, true)]
    [InlineData(9.5, 0, false)]
    [InlineData(9.4, 0, true)]
    [InlineData(10.5, 0, false)]
    [InlineData(10.6, 0, true)]
    public void TenStillSecondsKeepWhatHoldsThemTheProgramme(double seconds, int moving, bool advert)
    {
        AdvertRule beside = advert ? WithoutTheLogo : None;
        AdvertRule edge = advert ? ByTheEdge : None;
        AdvertRule whole = advert ? WholeBreak : None;
        BoundaryCandidate[] amidst = [Edge(0), Cut(600), Cut(615), Cut(630), Cut(637), Cut(637 + seconds), Cut(660), Edge(Length)];
        BoundaryCandidate[] end = [Edge(0), Cut(1740), Cut(1755), Cut(1770), Cut(1777), Cut(1777 + seconds), Edge(Length)];
        BoundaryCandidate[] start = [Edge(0), Cut(5), Cut(5 + seconds), Cut(27), Cut(42), Cut(57), Edge(Length)];

        Assert.Equal([None, Run, Run, beside, beside, beside, None], Rules(amidst, second => second is < 600 or >= 660, pictures: Standing(637, 637 + seconds, moving)));
        Assert.Equal([None, Run, Run, edge, edge, edge], Rules(end, second => second < 1740, pictures: Standing(1777, 1777 + seconds, moving)));
        Assert.Equal([edge, edge, edge, Run, Run, None], Rules(start, second => second >= 57, pictures: Standing(5, 5 + seconds, moving)));
        Assert.Equal(
            [.. AfterAPod, whole, whole, whole, None],
            RulesAfterAPod([Cut(900), Cut(957), Cut(957 + seconds), Cut(1020)], second => second is < 900 or >= 1020, pictures: Standing(957, 957 + seconds, moving)));
    }

    [Fact(DisplayName = "BR-CD-015, BR-CD-018: the programme after a sponsors' screen of 10 still seconds is not taken along with it, though the logo comes back late or the recording ends soon")]
    public void NothingBehindTenStillSecondsIsTakenAlong()
    {
        BoundaryCandidate[] late = [Edge(0), Cut(600), Cut(615), Cut(630), Cut(640), Cut(644.7), Edge(Length)];
        BoundaryCandidate[] end = [Edge(0), Cut(1740), Cut(1755), Cut(1770), Cut(1780), Edge(Length)];

        Assert.Equal([None, Run, Run, None, None, None], Rules(late, second => second is < 600 or >= 643, pictures: Standing(630, 640)));
        Assert.Equal([None, Run, Run, None, None], Rules(end, second => second is < 1740 or >= 1780, pictures: Standing(1770, 1780)));
    }

    [Theory(DisplayName = "BR-CD-017: pictures lost with the signal tell nothing, though the last one is kept in their place: what is left of the 10 seconds tells, and the length alone when nothing is")]
    [InlineData(630.3, 639.7, false, true)]
    [InlineData(630.3, 635, false, false)]
    [InlineData(630.3, 635, true, true)]
    [InlineData(635, 639.7, false, false)]
    [InlineData(635, 639.7, true, true)]
    public void PicturesLostWithTheSignalAreNotStill(double from, double to, bool moving, bool advert)
    {
        BoundaryCandidate[] candidates = [Edge(0), Cut(600), Cut(615), Cut(630), Cut(640), Edge(Length)];
        SyntheticReadings Losing(SyntheticReadings readings) => (moving ? readings.Still(from, to) : readings.Still(630, 640)).Unseen(from, to);

        Assert.Equal([None, Run, Run, advert ? ShortBeside : None, None], Rules(candidates, pictures: Losing));
    }

    [Fact(DisplayName = "BR-CD-017: a stretch of 10 seconds whose pictures never came is told by its length alone")]
    public void TenSecondsWithoutPicturesAreToldByTheirLength()
    {
        BoundaryCandidate[] candidates = [Edge(0), Cut(1700), Cut(1715), Cut(1730), Cut(1740), Edge(Length)];
        SegmentEvidence unseen = new SyntheticReadings(Length, reachSeconds: 1725).Evidence();

        Assert.Equal(ShortBeside, AdvertRules.Of(candidates, unseen, Context()).RuleOf(3));
    }

    [Theory(DisplayName = "BR-CD-017: beside adverts, the stretch to the very next silence is with them when it lasts 5 or 10 seconds, within 0.06 of a second")]
    [InlineData(5, true)]
    [InlineData(4.94, true)]
    [InlineData(4.93, false)]
    [InlineData(5.06, true)]
    [InlineData(5.07, false)]
    [InlineData(7, false)]
    [InlineData(10, true)]
    [InlineData(10.06, true)]
    [InlineData(10.07, false)]
    [InlineData(20, false)]
    public void AStretchOfFiveOrTenSecondsBesideAdvertsIsWithThem(double seconds, bool advert)
    {
        AdvertRule beside = advert ? ShortBeside : None;

        Assert.Equal([None, Run, Run, beside, None], Rules([Edge(0), Cut(600), Cut(615), Cut(630), Cut(630 + seconds), Edge(Length)]));
        Assert.Equal([None, beside, Run, Run, None], Rules([Edge(0), Cut(600 - seconds), Cut(600), Cut(615), Cut(630), Edge(Length)]));
    }

    [Fact(DisplayName = "BR-CD-017: a stretch of 5 seconds takes the next one in turn, a silence inside it takes it away, and one beside no advert is nothing")]
    public void ShortStretchesAreTakenInTurn()
    {
        Assert.Equal([None, Alone, ShortBeside, ShortBeside, None], Rules([Edge(0), Cut(600), Cut(630), Cut(635), Cut(645), Edge(Length)]));
        Assert.Equal([None, Alone, None, None, None], Rules([Edge(0), Cut(600), Cut(630), Cut(632), Cut(635), Edge(Length)]));
        Assert.Equal([None, None, None, None], Rules([Edge(0), Cut(600), Cut(605), Cut(615.6), Edge(Length)]));
    }

    [Theory(DisplayName = "BR-CD-017: beside adverts, the stretch to the very next silence is with them too when hard changes of the picture at its ends lie 5 seconds apart, within 0.2 of a second, and the logo is gone from it")]
    [InlineData(4.7, false)]
    [InlineData(4.8, true)]
    [InlineData(5, true)]
    [InlineData(5.2, true)]
    [InlineData(5.3, false)]
    [InlineData(10, false)]
    public void FiveSecondsBesideAdvertsAreMeasuredByThePictureToo(double seconds, bool advert)
        => Assert.Equal(OnBothSides(advert), RulesByThePicture(Over(630, 630.5), Over(629.5 + seconds, 630 + seconds), [630, 630 + seconds]));

    [Theory(DisplayName = "BR-CD-017: 5 seconds measured by the picture hold at least 0.2 of a second of silence at either end, unlike a sponsors' screen, whose voice starts with its picture")]
    [InlineData(0.2, 0.5, true)]
    [InlineData(0.19, 0.5, false)]
    [InlineData(0.5, 0.2, true)]
    [InlineData(0.5, 0.19, false)]
    [InlineData(0, 0.5, false)]
    public void FiveSecondsByThePictureHoldSilenceOfTheirOwn(double first, double last, bool advert)
        => Assert.Equal(OnBothSides(advert), RulesByThePicture(Over(629.4 + first, 630 + first), Over(635 - last, 635.6 - last), [630, 635]));

    [Theory(DisplayName = "BR-CD-017: the picture may change up to 0.2 of a second outside the silences at the ends of the 5 seconds, where the sound beside them runs into them")]
    [InlineData(0.2, 0, true)]
    [InlineData(0.21, 0, false)]
    [InlineData(0, 0.2, true)]
    [InlineData(0, 0.21, false)]
    public void ThePictureMayChangeJustOutsideTheSilences(double first, double last, bool advert)
        => Assert.Equal(OnBothSides(advert), RulesByThePicture(Over(630 + first, 630.6 + first), Over(634.4 - last, 635 - last), [630, 635]));

    [Theory(DisplayName = "BR-CD-017: the 5 seconds are measured from one hard change of the picture, of at least 20 of 255, to another")]
    [InlineData(20, 20, true)]
    [InlineData(19, 20, false)]
    [InlineData(20, 19, false)]
    public void FiveSecondsByThePictureLieBetweenHardChanges(int first, int last, bool advert)
        => Assert.Equal(
            OnBothSides(advert),
            RulesByThePicture(Over(630, 630.5), Over(634.5, 635), [], pictures: readings => readings.Cut(630, (first - 0.5) / 255).Cut(635, (last - 0.5) / 255)));

    [Theory(DisplayName = "BR-CD-017: the logo is gone from the 5 seconds measured by the picture when it is not seen in at least 70% of the seconds between their silences")]
    [InlineData(0, true)]
    [InlineData(1, true)]
    [InlineData(2, false)]
    [InlineData(4, false)]
    public void TheLogoIsGoneFromFiveSecondsByThePicture(int seen, bool advert)
        => Assert.Equal(OnBothSides(advert), RulesByThePicture(Over(630, 630.5), Over(634.5, 635), [630, 635], second => second >= 635 - seen));

    [Fact(DisplayName = "BR-CD-017: 5 seconds measured by the picture are nothing where no logo is known, where no advert is beside them, where a silence parts them, and where the advert beside them ends at no silence")]
    public void FiveSecondsByThePictureAreNothingOnTheirOwn()
    {
        BoundaryCandidate head = Over(630, 630.5);
        BoundaryCandidate tail = Over(634.5, 635);
        bool Shows(int second) => second is not ((>= 300 and < 345) or (>= 600 and < 635));
        SyntheticReadings Changing(SyntheticReadings readings) => readings.Cut(630, 1).Cut(635, 1);

        Assert.Equal([None, Run, Run, Run, None, Run, Run, ShortBeside, None], Rules([Edge(0), .. Pod, Cut(600), Cut(615), head, tail, Edge(Length)], Shows, pictures: Changing));
        Assert.Equal([None, Run, Run, Run, None, Run, Run, None, None], Rules([Edge(0), .. Pod, Cut(600), Cut(615), head, tail, Edge(Length)], pictures: Changing));
        Assert.Equal([None, Run, Run, Run, None, None, None], Rules([Edge(0), .. Pod, head, tail, Edge(Length)], Shows, pictures: Changing));
        Assert.Equal([None, Run, Run, Run, None, Run, Run, None, None, None], Rules([Edge(0), .. Pod, Cut(600), Cut(615), head, Cut(632.4), tail, Edge(Length)], Shows, pictures: Changing));
        Assert.Equal(
            [None, Run, Run, Run, None, Heard, None, None],
            Rules([Edge(0), .. Pod, Shallow(600), Shallow(630), tail, Edge(Length)], Shows, Context(catalog: [Sound(600, 630, SegmentKind.Break, 0.9)]), Changing));
    }

    [Fact(DisplayName = "BR-CD-017: a longer advert with a silence of its own 5 seconds from its end is taken whole, before the picture is asked for 5 seconds")]
    public void ALongerAdvertIsTakenBeforeFiveSecondsByThePicture()
    {
        BoundaryCandidate[] before = [Edge(0), Cut(565.4), Cut(570), Over(594.9, 595.6), Cut(600), Cut(615), Cut(630), Edge(Length)];
        BoundaryCandidate[] after = [Edge(0), Cut(600), Cut(615), Cut(630), Over(634.4, 635.3), Cut(660), Cut(664.4), Edge(Length)];
        bool ShowsAround(int second) => second is < 570 or >= 630;
        bool Shows(int second) => second is < 600 or >= 660;

        Assert.Equal([None, None, WithoutTheLogo, WithoutTheLogo, Run, Run, None], Rules(before, ShowsAround, pictures: readings => readings.Cut(595, 1).Cut(600, 1)));
        Assert.Equal([None, WithoutTheLogo, WithoutTheLogo, Run, Run, None], Rules([before[0], .. before[2..]], ShowsAround, pictures: readings => readings.Cut(595, 1).Cut(600, 1)));
        Assert.Equal([None, Run, Run, WithoutTheLogo, WithoutTheLogo, None, None], Rules(after, Shows, pictures: readings => readings.Cut(630, 1).Cut(635, 1)));
    }

    [Fact(DisplayName = "BR-CD-017, BR-CD-031: a break with a silence 5 seconds from the adverts it ends with is taken whole, before the picture is asked for 5 seconds")]
    public void ABreakIsTakenBeforeFiveSecondsByThePicture()
        => Assert.Equal(
            [.. AfterAPod, WholeBreak, WholeBreak, Run, Run, None],
            RulesAfterAPod(
                [Cut(900), Over(999.8, 1000.6), Cut(1005), Cut(1020), Cut(1035)],
                second => second is < 900 or >= 1035 || (second < 1000 && second % 5 is 0),
                pictures: readings => readings.Cut(1000, 1).Cut(1005, 1)));

    [Fact(DisplayName = "BR-CD-017, BR-CD-018: 5 seconds measured by the picture are parted from the programme behind them before the recording's edge is asked")]
    public void FiveSecondsByThePictureAreTakenBeforeTheEdge()
        => Assert.Equal(
            [None, Run, Run, ShortBeside, None],
            Rules(
                [Edge(0), Cut(1748), Cut(1763), Over(1778, 1778.5), Over(1782.5, 1783), Edge(Length)],
                second => second is < 1748 or >= 1783,
                pictures: readings => readings.Cut(1778, 1).Cut(1783, 1)));

    [Fact(DisplayName = "BR-CD-017: nothing beyond 5 seconds measured by the picture is taken, their silence being no place to count a length from: neither the next 5 seconds nor an advert")]
    public void NothingBeyondFiveSecondsByThePictureIsTaken()
    {
        BoundaryCandidate[] next = [Edge(0), Cut(600), Cut(615), Over(630, 630.5), Over(634.7, 635.3), Over(639.4, 639.9), Edge(Length)];
        BoundaryCandidate[] advert = [Edge(0), Cut(600), Cut(615), Over(630, 630.5), Over(634.5, 635), Cut(650.05), Cut(655.05), Edge(Length)];

        Assert.Equal([None, Run, Run, ShortBeside, None, None], Rules(next, second => second is < 600 or >= 640, pictures: readings => readings.Cut(630, 1).Cut(635, 1).Cut(640, 1)));
        Assert.Equal([None, Run, Run, ShortBeside, None, None, None], Rules(advert, second => second is < 600 or >= 656, pictures: readings => readings.Cut(630, 1).Cut(635, 1)));
    }

    [Theory(DisplayName = "BR-CD-017: a longer advert whose far end holds no silence is not counted on into the programme from the 5 seconds the picture tells of it")]
    [InlineData(664.4, 660)]
    [InlineData(739.9, 725)]
    public void NoLengthIsCountedFromFiveSecondsByThePicture(double silence, int backAt)
    {
        BoundaryCandidate[] behind = [Edge(0), Cut(600), Cut(615), Cut(630), Over(634.4, 635.3), Cut(silence), Edge(Length)];
        BoundaryCandidate[] before = [Edge(0), Cut(1230 - silence), Over(594.7, 595.6), Cut(600), Cut(615), Cut(630), Edge(Length)];

        Assert.Equal([None, Run, Run, ShortBeside, None, None], Rules(behind, second => second < 600 || second >= backAt, Variety, readings => readings.Cut(630, 1).Cut(635, 1)));
        Assert.Equal([None, None, ShortBeside, Run, Run, None], Rules(before, second => second < 1230 - backAt || second >= 630, Variety, readings => readings.Cut(595, 1).Cut(600, 1)));
    }

    [Fact(DisplayName = "BR-CD-017: 5 seconds are measured by the picture on both sides of the same adverts")]
    public void FiveSecondsByThePictureAreTakenOnBothSides()
        => Assert.Equal(
            [None, ShortBeside, Run, Run, ShortBeside, None],
            Rules(
                [Edge(0), Over(594.5, 595), Over(599.5, 600), Cut(615), Over(630, 630.5), Over(634.5, 635), Edge(Length)],
                second => second is < 595 or >= 635,
                pictures: readings => readings.Cut(595, 1).Cut(600, 1).Cut(630, 1).Cut(635, 1)));

    [Theory(DisplayName = "BR-CD-014, BR-CD-017: nothing before the next episode's preview is measured by the picture, as nothing before it is found by its length")]
    [InlineData(3, 2, false)]
    [InlineData(0.5, 0.5, true)]
    public void FiveSecondsByThePictureBeforeAPreviewAreNothing(double head, double tail, bool advert)
        => Assert.Equal(
            advert ? [None, ShortBeside, Run, Run, Run, None] : [None, None, None, Run, Run, None],
            Rules(
                [Edge(0), Over(1685, 1685.5), Cut(1690, head), Cut(1705, tail), Cut(1720), Cut(1735), Edge(Length)],
                second => second is < 1685 or >= 1735,
                pictures: readings => readings.Cut(1685, 1).Cut(1690, 1)));

    [Theory(DisplayName = "BR-CD-017: beside adverts, 15 seconds parted by a silence into 3 and 12 are one advert, whichever comes first: the 3 within 0.06 of a second, and the 15 within a tenth")]
    [InlineData(3, 12, true)]
    [InlineData(12, 3, true)]
    [InlineData(2.94, 12.06, true)]
    [InlineData(2.93, 12.07, false)]
    [InlineData(3.06, 11.94, true)]
    [InlineData(3.07, 11.93, false)]
    [InlineData(3, 12.1, true)]
    [InlineData(3, 12.11, false)]
    [InlineData(3, 11.9, true)]
    [InlineData(3, 11.89, false)]
    [InlineData(12.1, 3, true)]
    [InlineData(12.11, 3, false)]
    [InlineData(7, 8, false)]
    [InlineData(3, 27, false)]
    [InlineData(3, 57, false)]
    public void FifteenSecondsInTwoPartsBesideAdvertsAreOneAdvert(double first, double second, bool advert)
    {
        AdvertRule beside = advert ? InTwoParts : None;

        Assert.Equal([None, Run, Run, beside, beside, None], Rules([Edge(0), Cut(600), Cut(615), Cut(630), Cut(630 + first), Cut(630 + first + second), Edge(Length)]));
        Assert.Equal([None, beside, beside, Run, Run, None], Rules([Edge(0), Cut(600 - first - second), Cut(600 - second), Cut(600), Cut(615), Cut(630), Edge(Length)]));
    }

    [Fact(DisplayName = "BR-CD-017: 15 seconds in two parts are no advert beside none, in three parts, or where the programme's logo stays on")]
    public void FifteenSecondsInTwoPartsMayBeTheProgramme()
    {
        BoundaryCandidate[] after = [Edge(0), Cut(600), Cut(615), Cut(630), Cut(633), Cut(645), Edge(Length)];
        BoundaryCandidate[] before = [Edge(0), Cut(585), Cut(597), Cut(600), Cut(615), Cut(630), Edge(Length)];

        Assert.Equal([None, None, None, None], Rules([Edge(0), Cut(600), Cut(603), Cut(615), Edge(Length)]));
        Assert.Equal([None, Run, Run, None, None, None, None], Rules([Edge(0), Cut(600), Cut(615), Cut(630), Cut(633), Cut(639), Cut(645), Edge(Length)]));
        Assert.Equal([None, Run, Run, InTwoParts, InTwoParts, None], Rules(after, second => second is not (>= 600 and < 645)));
        Assert.Equal([None, Run, Run, None, None, None], Rules(after, second => second is not (>= 600 and < 630)));
        Assert.Equal([None, InTwoParts, InTwoParts, Run, Run, None], Rules(before, second => second is not (>= 585 and < 630)));
        Assert.Equal([None, None, None, Run, Run, None], Rules(before, second => second is not (>= 600 and < 630)));
    }

    [Theory(DisplayName = "BR-CD-017: 15 seconds in two parts after a silence of at least 2.5 seconds and before one of at least 1.3 seconds are the next episode's preview, as 15 seconds in one part are")]
    [InlineData(3, 2, false)]
    [InlineData(2.5, 1.3, false)]
    [InlineData(2.48, 1.3, true)]
    [InlineData(2.5, 1.28, true)]
    public void APreviewInTwoPartsStaysTheProgramme(double head, double tail, bool advert)
    {
        AdvertRule beside = advert ? InTwoParts : None;

        Assert.Equal([None, Run, Run, beside, beside, None], Rules([Edge(0), Cut(600), Cut(615), Cut(630, head), Cut(642), Cut(645, tail), Edge(Length)]));
        Assert.Equal([None, beside, beside, Run, Run, None], Rules([Edge(0), Cut(585, head), Cut(597), Cut(600, tail), Cut(615), Cut(630), Edge(Length)]));
    }

    [Fact(DisplayName = "BR-CD-017: 15 seconds in two parts are no advert where a known opening or ending is heard, unless adverts hold more than a second of it")]
    public void AKnownThemeInTwoPartsStaysTheProgramme()
    {
        BoundaryCandidate[] after = [Edge(0), Cut(600), Cut(615), Cut(630), Cut(633), Cut(645), Edge(Length)];
        BoundaryCandidate[] before = [Edge(0), Cut(585), Cut(597), Cut(600), Cut(615), Cut(630), Edge(Length)];

        Assert.Equal([None, Run, Run, None, None, None], Rules(after, context: Context(catalog: [Sound(630, 720, SegmentKind.Opening, 0.8)])));
        Assert.Equal([None, None, None, Run, Run, None], Rules(before, context: Context(catalog: [Sound(510, 600, SegmentKind.Ending, 0.8)])));
        Assert.Equal([None, Run, Run, InTwoParts, InTwoParts, None], Rules(after, context: Context(catalog: [Sound(620, 645, SegmentKind.Opening, 0.8)])));
    }

    [Theory(DisplayName = "BR-CD-017: 15 seconds in two parts are the programme's own announcement where its logo stays on for the 12, though it is gone from the other 3")]
    [InlineData(12, 630, 642, false)]
    [InlineData(3, 633, 645, false)]
    [InlineData(12, 642, 645, true)]
    [InlineData(3, 630, 633, true)]
    public void TheProgrammesOwnAnnouncementStaysTheProgramme(double first, int shownFrom, int shownUntil, bool advert)
    {
        AdvertRule beside = advert ? InTwoParts : None;

        Assert.Equal(
            [None, Run, Run, beside, beside, None],
            Rules(
                [Edge(0), Cut(600), Cut(615), Cut(630), Cut(630 + first), Cut(645), Edge(Length)],
                second => second is < 600 or >= 645 || (second >= shownFrom && second < shownUntil)));
        Assert.Equal(
            [None, beside, beside, Run, Run, None],
            Rules(
                [Edge(0), Cut(585), Cut(585 + first), Cut(600), Cut(615), Cut(630), Edge(Length)],
                second => second is < 585 or >= 630 || (second >= shownFrom - 45 && second < shownUntil - 45)));
    }

    [Fact(DisplayName = "BR-CD-017: 15 seconds in two parts take what lies beside them in turn")]
    public void FifteenSecondsInTwoPartsAreTakenInTurn()
        => Assert.Equal(
            [None, Alone, InTwoParts, InTwoParts, ShortBeside, InTwoParts, InTwoParts, None],
            Rules([Edge(0), Cut(600), Cut(630), Cut(642), Cut(645), Cut(650), Cut(653), Cut(665), Edge(Length)]));

    [Fact(DisplayName = "BR-CD-014: a stretch as long as an advert in which nothing but still pictures follow one another every 5 seconds is the programme's title or its sponsors, in the middle of adverts too")]
    public void StillPicturesEveryFiveSecondsAreTheProgramme()
    {
        BoundaryCandidate[] candidates = [Edge(0), Cut(600), Cut(615), Cut(630), Cut(645), Cut(660), Edge(Length)];

        Assert.Equal([None, Run, Run, Run, Run, None], Rules(candidates));
        Assert.Equal([None, Run, Run, Run, Run, None], Rules(candidates, pictures: readings => readings.Still(615, 630)));
        Assert.Equal([None, Alone, None, Run, Run, None], Rules(candidates, pictures: Sponsors(615, 630)));
        Assert.Equal([None, Alone, None, Run, Run, None], Rules(candidates, second => second is < 600 or >= 660, pictures: Sponsors(615, 630)));
    }

    [Theory(DisplayName = "BR-CD-014: two adverts whose silences reach far to one side are found where the picture changes, by a change of at least 8 of 255, unless the programme's logo stays as usual")]
    [InlineData(8, true)]
    [InlineData(7, false)]
    public void AdvertsBetweenLopsidedSilencesAreFoundByThePicture(int change, bool adverts)
    {
        BoundaryCandidate[] candidates = [Edge(0), Over(675.7, 676.7), Over(735.2, 736.9), Over(793.5, 795.7), Edge(Length)];
        AdvertRule rule = adverts ? Run : None;
        SyntheticReadings Changing(SyntheticReadings readings) => readings.Cut(675.7, change / 255.0).Cut(735.7, change / 255.0).Cut(795.7, change / 255.0);

        Assert.Equal([None, None, None, None], Rules(candidates));
        Assert.Equal([None, rule, rule, None], Rules(candidates, pictures: Changing));
        Assert.Equal([None, rule, rule, None], Rules(candidates, second => second is < 676 or >= 795, pictures: Changing));
        Assert.Equal(
            [None, Run, Run, Run, Run, Run, Run, None, None, None, None],
            Rules([Edge(0), Cut(240), Cut(300), Cut(360), Cut(420), Cut(480), Cut(540), Cut(600), .. candidates[1..]], second => second is not (>= 240 and < 600), pictures: Changing));
    }

    [Fact(DisplayName = "BR-CD-014: between silences that reach far to one side, still pictures every 5 seconds and the programme's logo are looked for between the changes of the picture")]
    public void TheProgrammeIsLookedForBetweenTheChangesOfThePicture()
    {
        BoundaryCandidate[] sponsored = [Edge(0), Cut(670), Cut(685), Over(697, 700), Over(714.9, 716), Edge(Length)];
        BoundaryCandidate[] pods = [Edge(0), Cut(240), Cut(300), Cut(360), Cut(420), Cut(670), Cut(685), Over(695, 700), Over(714.9, 716.1), Edge(Length)];
        SyntheticReadings Changing(SyntheticReadings readings) => readings.Cut(700, 0.2).Cut(715, 0.2);

        Assert.Equal([None, Run, Run, None, None], Rules(sponsored, pictures: readings => Changing(readings.Still(700, 715).Cut(705, 0.2).Cut(710, 0.2))));
        Assert.Equal([None, Run, Run, Run, None], Rules(sponsored, pictures: Changing));
        Assert.Equal([None, Run, Run, Run, None, Run, Run, None, None], Rules(pods, second => second is not ((>= 240 and < 420) or (>= 670 and < 700) or 705 or 710 or 715), pictures: Changing));
        Assert.Equal([None, Run, Run, Run, None, Run, Run, Run, None], Rules(pods, second => second is not ((>= 240 and < 420) or (>= 670 and < 716)), pictures: Changing));
    }

    [Fact(DisplayName = "BR-CD-019: a sound known for an advert is one over still pictures every 5 seconds too")]
    public void AKnownAdvertMayBeStillPictures()
        => Assert.Equal(
            [None, Heard, None],
            Rules([Edge(0), Cut(600), Cut(620), Edge(Length)], context: Context(catalog: [Sound(600, 620, SegmentKind.Break, 0.9)]), pictures: Sponsors(600, 620)));

    [Fact(DisplayName = "BR-CD-018: still pictures every 5 seconds before the first adverts or after the last are no advert the recording's edge cuts, and neither is what holds them between its silences")]
    public void StillPicturesAtTheEdgeAreTheProgramme()
    {
        BoundaryCandidate[] start = [Edge(0), Cut(15), Cut(30), Cut(45), Edge(Length)];
        BoundaryCandidate[] end = [Edge(0), Cut(1755), Cut(1770), Cut(1785), Edge(Length)];
        BoundaryCandidate[] startParted = [Edge(0), Cut(12), Cut(19), Cut(34), Cut(49), Edge(Length)];
        BoundaryCandidate[] endParted = [Edge(0), Cut(1755), Cut(1770), Cut(1785), Cut(1797), Edge(Length)];

        Assert.Equal([ByTheEdge, Run, Run, None], Rules(start));
        Assert.Equal([None, Run, Run, None], Rules(start, pictures: Sponsors(0, 15)));
        Assert.Equal([None, Run, Run, ByTheEdge], Rules(end));
        Assert.Equal([None, Run, Run, None], Rules(end, pictures: Sponsors(1785, 1800)));
        Assert.Equal([ByTheEdge, ByTheEdge, Run, Run, None], Rules(startParted));
        Assert.Equal([None, None, Run, Run, None], Rules(startParted, pictures: Sponsors(0, 12)));
        Assert.Equal([None, Run, Run, ByTheEdge, ByTheEdge], Rules(endParted));
        Assert.Equal([None, Run, Run, None, None], Rules(endParted, pictures: Sponsors(1785, 1797)));
    }

    [Fact(DisplayName = "BR-CD-015, BR-CD-017: still pictures every 5 seconds stay the programme beside adverts, though the logo is gone from them and whatever their length")]
    public void StillPicturesEveryFiveSecondsAreNotTakenWithTheAdvertsBeside()
    {
        BoundaryCandidate[] parted = [Edge(0), Cut(600), Cut(615), Cut(630), Cut(637), Cut(645), Edge(Length)];
        BoundaryCandidate[] ten = [Edge(0), Cut(600), Cut(615), Cut(630), Cut(640), Edge(Length)];
        BoundaryCandidate[] twoParts = [Edge(0), Cut(600), Cut(615), Cut(630), Cut(633), Cut(645), Edge(Length)];
        bool Shows(int second) => second is < 600 or >= 645;

        Assert.Equal([None, Run, Run, WithoutTheLogo, WithoutTheLogo, None], Rules(parted, Shows));
        Assert.Equal([None, Run, Run, None, None, None], Rules(parted, Shows, pictures: Sponsors(630, 645)));
        Assert.Equal([None, Run, Run, ShortBeside, None], Rules(ten));
        Assert.Equal([None, Run, Run, None, None], Rules(ten, pictures: Sponsors(630, 640)));
        Assert.Equal([None, Run, Run, None, None, None], Rules(twoParts, pictures: Sponsors(630, 645)));
    }

    [Fact(DisplayName = "BR-CD-015, BR-CD-017: still pictures every 5 seconds between two silences keep all that lies up to the next advert's length the programme, though the logo is gone from it")]
    public void StillPicturesInAPartKeepTheWholeTheProgramme()
    {
        BoundaryCandidate[] title = [Edge(0), Cut(600), Cut(615), Cut(630), Cut(633), Cut(645), Edge(Length)];
        BoundaryCandidate[] titleLast = [Edge(0), Cut(585), Cut(597), Cut(600), Cut(615), Cut(630), Edge(Length)];
        BoundaryCandidate[] amidst = [Edge(0), Cut(600), Cut(615), Cut(630), Cut(637), Cut(647), Cut(660), Edge(Length)];

        Assert.Equal([None, Run, Run, None, None, None], Rules(title, pictures: Sponsors(633, 645)));
        Assert.Equal([None, Run, Run, None, None, None], Rules(title, second => second is < 600 or >= 645, pictures: Sponsors(633, 645)));
        Assert.Equal([None, None, None, Run, Run, None], Rules(titleLast, pictures: Sponsors(585, 597)));
        Assert.Equal([None, Run, Run, WithoutTheLogo, WithoutTheLogo, WithoutTheLogo, None], Rules(amidst, second => second is < 600 or >= 660));
        Assert.Equal([None, Run, Run, None, None, None, None], Rules(amidst, second => second is < 600 or >= 660, pictures: Sponsors(637, 647)));
    }

    [Theory(DisplayName = "BR-CD-019: a stretch whose sound is known for an advert in two series or on two stations is one with nothing beside it, and one known less surely, as from one series alone, or for anything else is not")]
    [InlineData(SegmentKind.Break, 0.9, true)]
    [InlineData(SegmentKind.Break, 0.89, false)]
    [InlineData(SegmentKind.Break, 0.6, false)]
    [InlineData(SegmentKind.Break, 0.5, false)]
    [InlineData(SegmentKind.Programme, 0.9, false)]
    [InlineData(SegmentKind.Opening, 0.9, false)]
    public void ASoundKnownForAnAdvertElsewhereIsOne(SegmentKind heardAs, double confidence, bool advert)
    {
        SegmentContext context = Context(catalog: [Sound(600, 620, heardAs, confidence)]);

        Assert.Equal([None, advert ? Heard : None, None], Rules([Edge(0), Shallow(600), Shallow(620), Edge(Length)], context: context));
    }

    [Fact(DisplayName = "BR-CD-019: a sound known for an advert is none where the programme's logo stays as usual, judged over the whole of what the sound covers")]
    public void ASoundTheLogoStaysThroughIsNoAdvert()
    {
        BoundaryCandidate[] candidates = [Edge(0), Cut(300), Cut(315), Cut(330), Shallow(600), Shallow(607), Shallow(620), Edge(Length)];
        SegmentContext context = Context(catalog: [Sound(600, 620, SegmentKind.Break, 0.9)]);

        Assert.Equal([None, Run, Run, None, Heard, Heard, None], Rules(candidates, second => second is not ((>= 300 and < 330) or (>= 600 and < 620)), context));
        Assert.Equal([None, Run, Run, None, Heard, Heard, None], Rules(candidates, second => second is not ((>= 300 and < 330) or (>= 607 and < 620)), context));
        Assert.Equal([None, Run, Run, None, None, None, None], Rules(candidates, second => second is not (>= 300 and < 330), context));
    }

    [Fact(DisplayName = "BR-CD-019: of two known sounds that follow each other each is judged on its own, so one the logo stays through is no advert whatever comes after it, and a segment under both goes with the one that covers more of it")]
    public void EachKnownSoundIsJudgedOnItsOwn()
    {
        BoundaryCandidate[] candidates = [Edge(0), Cut(300), Cut(315), Cut(330), Shallow(600), Shallow(620), Shallow(635), Edge(Length)];
        CatalogHeard first = Sound(600, 620, SegmentKind.Break, 0.9);
        CatalogHeard second = Sound(620, 635, SegmentKind.Break, 0.9);
        CatalogHeard early = Sound(612, 635, SegmentKind.Break, 0.9);
        bool Shows(int at) => at is not ((>= 300 and < 330) or (>= 620 and < 635));

        Assert.Equal([None, Run, Run, None, None, Heard, None], Rules(candidates, Shows, Context(catalog: [first, second])));
        Assert.Equal([None, Run, Run, None, None, Heard, None], Rules(candidates, Shows, Context(catalog: [early, first])));
        Assert.Equal([None, Run, Run, None, Heard, Heard, None], Rules(candidates, second => second is not ((>= 300 and < 330) or (>= 600 and < 635)), Context(catalog: [first, second])));
    }

    [Fact(DisplayName = "BR-CD-019: what is known by its sound takes along what lies beside it as any advert does, and the length of an advert is named before its sound")]
    public void WhatIsKnownByItsSoundIsAnAdvertLikeAnyOther()
    {
        SegmentContext context = Context(catalog: [Sound(600, 620, SegmentKind.Break, 0.9), Sound(900, 930, SegmentKind.Break, 0.9)]);

        Assert.Equal(
            [None, Heard, ShortBeside, None, Alone, None],
            Rules([Edge(0), Cut(600), Cut(620), Cut(625), Cut(900), Cut(930), Edge(Length)], context: context));
    }

    [Theory(DisplayName = "BR-CD-018: what lies between the recording's start and its first cut is an advert cut by the edge when an advert follows it and it is no longer than half a minute and half a second, however many segments it holds")]
    [InlineData(7, true)]
    [InlineData(30.5, true)]
    [InlineData(30.6, false)]
    [InlineData(300, false)]
    public void AnAdvertCutByTheStartIsAnAdvert(double first, bool advert)
    {
        BoundaryCandidate[] candidates = [Edge(0), Plain(3), Cut(first), Cut(first + 15), Cut(first + 45), Edge(Length)];
        AdvertRule edge = advert ? ByTheEdge : None;

        Assert.Equal([edge, edge, Run, Run, None], Rules(candidates));
    }

    [Theory(DisplayName = "BR-CD-018: what lies between the last cut and the recording's end is an advert cut by the edge on the same terms")]
    [InlineData(7, true)]
    [InlineData(30.5, true)]
    [InlineData(30.6, false)]
    [InlineData(300, false)]
    public void AnAdvertCutByTheEndIsAnAdvert(double last, bool advert)
    {
        BoundaryCandidate[] candidates = [Edge(0), Cut(Length - last - 45), Cut(Length - last - 15), Cut(Length - last), Plain(Length - 3), Edge(Length)];
        AdvertRule edge = advert ? ByTheEdge : None;

        Assert.Equal([None, Run, Run, edge, edge], Rules(candidates));
    }

    [Theory(DisplayName = "BR-CD-018: how far a cut lies from the recording's edge is measured to the middle of its silence, however long the silence is")]
    [InlineData(29.4, 31.4, true)]
    [InlineData(29.6, 31.6, false)]
    [InlineData(30.2, 30.8, true)]
    public void TheEdgeIsMeasuredToTheMiddleOfTheCut(double starts, double ends, bool advert)
    {
        double first = (starts + ends) / 2;
        AdvertRule edge = advert ? ByTheEdge : None;

        Assert.Equal([edge, Run, Run, None], Rules([Edge(0), Over(starts, ends), Cut(first + 15), Cut(first + 45), Edge(Length)]));
        Assert.Equal([None, Run, Run, edge], Rules([Edge(0), Cut(Length - first - 45), Cut(Length - first - 15), Over(Length - ends, Length - starts), Edge(Length)]));
    }

    [Fact(DisplayName = "BR-CD-018: the edge cuts an advert beside any advert, whichever rule decided it, and none beside the programme or over a known opening")]
    public void WhatTheEdgeCutIsAnAdvertBesideAnyAdvert()
    {
        Assert.Equal([ByTheEdge, Alone, None], Rules([Edge(0), Cut(7), Cut(37), Edge(Length)]));
        Assert.Equal([None, Alone, ByTheEdge], Rules([Edge(0), Cut(Length - 28), Cut(Length - 13), Edge(Length)]));
        Assert.Equal([None, Alone, ShortBeside, ByTheEdge], Rules([Edge(0), Cut(Length - 28), Cut(Length - 13), Cut(Length - 8), Edge(Length)]));
        Assert.Equal([None, Heard, ByTheEdge], Rules([Edge(0), Cut(1750), Cut(1780), Edge(Length)], context: Context(catalog: [Sound(1750, 1780, SegmentKind.Break, 0.9)])).Select(rule => rule is Alone ? Heard : rule));
        Assert.Equal([None, None, Run, Run, None], Rules([Edge(0), Cut(7), Cut(307), Cut(322), Cut(337), Edge(Length)]));
        Assert.Equal([None, None, None], Rules([Edge(0), Cut(7), Cut(37.3), Edge(Length)]));
        Assert.Equal([None, Alone, None], Rules([Edge(0), Cut(20), Cut(50), Edge(Length)], context: Context(catalog: [Sound(0, 20, SegmentKind.Opening, 0.8)])));
    }

    [Fact(DisplayName = "BR-CD-018: nothing is cut by the recording's start where the programme starts after it, and nothing is cut by an edge where the programme's logo stays as usual")]
    public void TheEdgeCutsNothingOfTheProgramme()
    {
        BoundaryCandidate[] start = [Edge(0), Cut(7), Cut(22), Cut(37), Edge(Length)];
        BoundaryCandidate[] end = [Edge(0), Cut(Length - 50), Cut(Length - 35), Cut(Length - 20), Edge(Length)];

        Assert.Equal([BeforeTheProgramme, Run, Run, None], Rules(start, context: Context(starts: 5)));
        Assert.Equal([ByTheEdge, Run, Run, None], Rules(start));
        Assert.Equal([ByTheEdge, Run, Run, None], Rules(start, second => second >= 37));
        Assert.Equal([None, Run, Run, None], Rules(start, second => second is < 7 or >= 37));
        Assert.Equal([None, Run, Run, ByTheEdge], Rules(end, second => second < Length - 50));
        Assert.Equal([None, Run, Run, None], Rules(end, second => second is < (int)Length - 50 or >= (int)Length - 20));
    }

    [Fact(DisplayName = "BR-CD-018: a recording's edge that took in a cut ends an advert as any cut does, measured from the middle of that cut's silence, and what it leaves short of an advert's length is still cut by the edge")]
    public void AnEdgeThatIsACutEndsAnAdvert()
    {
        BoundaryCandidate start = Edge(0) with { Cues = BoundaryCue.RecordingEdge | BoundaryCue.AdvertCut, Cut = new AdvertCut(Seconds(0.3), Seconds(0.6)) };

        Assert.Equal([Run, Run, None], Rules([start, Cut(15.7), Cut(30.7), Edge(Length)]));
        Assert.Equal([ByTheEdge, Run, Run, None], Rules([start, Cut(7), Cut(22), Cut(37), Edge(Length)]));
    }

    [Fact(DisplayName = "BR-CD-014: a candidate that is no cut, inside an advert, parts it in two decided by the rule of the whole, and nothing is decided with no cut at all")]
    public void EveryPartOfAnAdvertIsDecidedAsTheWhole()
    {
        Assert.Equal([None, Run, Run, Run, ShortBeside, None], Rules([Edge(0), Cut(600), Cut(615), Plain(620), Cut(630), Cut(635), Edge(Length)]));
        Assert.Equal([None, None], Rules([Edge(0), Plain(600), Edge(Length)]));
        Assert.Equal([None], Rules([Edge(0), Edge(Length)]));
    }

    private static readonly BoundaryCandidate[] Pod = [Cut(300), Cut(315), Cut(330), Cut(345)];

    private static readonly AdvertRule[] AfterAPod = [None, Run, Run, Run, None];

    private static AdvertRule[] RulesAfterAPod(BoundaryCandidate[] after, Func<int, bool> shows, IReadOnlyList<CatalogHeard>? catalog = null, Func<SyntheticReadings, SyntheticReadings>? pictures = null)
        => Rules([Edge(0), .. Pod, .. after, Edge(Length)], Around(shows), Context(genres: [new ProgrammeGenre(5, 0)], catalog: catalog), pictures);

    private static Func<int, bool> Around(Func<int, bool> shows) => second => shows(second) && second is not (>= 300 and < 345);

    private static AdvertRule[] OnBothSides(bool advert) => advert ? [ShortBeside, ShortBeside] : [None, None];

    private static AdvertRule[] RulesByThePicture(BoundaryCandidate head, BoundaryCandidate tail, double[] changes, Func<int, bool>? shows = null, Func<SyntheticReadings, SyntheticReadings>? pictures = null)
    {
        double from = head.At.TotalSeconds;
        double to = tail.At.TotalSeconds;
        SyntheticReadings Changing(SyntheticReadings readings) => changes.Aggregate(pictures?.Invoke(readings) ?? readings, (changed, at) => changed.Cut(at, 1));
        bool Seen(int second, double first, double end) => second < first || second >= end || (second >= from && second < to && shows?.Invoke(second) is true);
        AdvertRule[] after = Rules([Edge(0), Cut(from - 30), Cut(from - 15), head, tail, Edge(Length)], second => Seen(second, from - 30, to), pictures: Changing);
        AdvertRule[] before = Rules([Edge(0), head, tail, Cut(to + 15), Cut(to + 30), Edge(Length)], second => Seen(second, from, to + 30), pictures: Changing);

        Assert.Equal([None, Run, Run], after[..3]);
        Assert.Equal([Run, Run, None], before[2..]);

        return [after[3], before[1]];
    }

    private static Func<SyntheticReadings, SyntheticReadings> Pauses(params double[] middles)
        => readings => middles.Aggregate(readings, (paused, at) => paused.QuietAround(at, 0.5, SyntheticReadings.Hushed).Cut(at, ThemesByLength.LeastChange / 255.0));

    private static Func<SyntheticReadings, SyntheticReadings> Standing(double from, double to, int moving = 0)
        => readings => Enumerable.Range(0, moving)
            .Aggregate(readings.Still(from + 0.5, to - 0.4).Cut(from + 3, 1).Cut(from + 7.8, 1), (still, frame) => still.Cut(from + 1 + (frame / 10.0), 1.5 / 255));

    private static Func<SyntheticReadings, SyntheticReadings> Sponsors(double from, double to) => readings => readings.Still(from, to).Cut(from + 5, SponsorPictures.HardChange / 255.0);

    private static Func<SyntheticReadings, SyntheticReadings> Busy(int from, int to, Func<int, bool> logo)
    {
        byte[] drawn = Drawn((int)Length, TopRight, second => second < from || second >= to ? second is not (>= 300 and < 420) : logo(second), 1);
        byte[] around = Drawn((int)Length, [.. Rectangle(1, 12, 0, 18, 9).Except(TopRight)], second => second >= from && second < to, 2);

        return readings => readings.Corners([.. drawn.Zip(around, (one, other) => (byte)(one | other))]);
    }

    private static (double From, double To)[] Announced(BoundaryCandidate[] candidates, SegmentContext context)
        => [.. AdvertRules.Of(candidates, new SyntheticReadings(Length).Evidence(), context).Announcements.Select(stretch => (stretch.Starts.TotalSeconds, stretch.Ends.TotalSeconds))];

    private static AdvertRule[] Rules(BoundaryCandidate[] candidates, Func<int, bool>? shows = null, SegmentContext? context = null, Func<SyntheticReadings, SyntheticReadings>? pictures = null)
    {
        SyntheticReadings readings = pictures is null ? new(Length) : pictures(new(Length));
        SegmentEvidence evidence = (shows is null ? readings : readings.Corners(Drawn((int)Length, TopRight, shows, 1))).Evidence();
        AdvertRules adverts = AdvertRules.Of(candidates, evidence, context ?? Context());

        return [.. Enumerable.Range(0, candidates.Length - 1).Select(adverts.RuleOf)];
    }

    private static BoundaryCandidate Edge(double at) => new(Seconds(at), BoundaryCue.RecordingEdge);

    private static BoundaryCandidate Cut(double at, double lasting = 0.5)
        => new(Seconds(at), BoundaryCue.Silence | BoundaryCue.SilentCut | BoundaryCue.AdvertCut)
        {
            Cut = new AdvertCut(Seconds(at), Seconds(lasting)),
        };

    private static BoundaryCandidate Over(double starts, double ends) => Cut((starts + ends) / 2, ends - starts);

    private static BoundaryCandidate Shallow(double at) => new(Seconds(at), BoundaryCue.Silence | BoundaryCue.SilentCut);

    private static BoundaryCandidate Plain(double at) => new(Seconds(at), BoundaryCue.Black);

    private static CatalogHeard Sound(double starts, double ends, SegmentKind kind, double confidence)
        => new(Seconds(starts), Seconds(ends), kind, confidence);

    private static SegmentContext Context(double? starts = null, IReadOnlyList<ProgrammeGenre>? genres = null, IReadOnlyList<CatalogHeard>? catalog = null, double? ends = null)
        => new(starts is double from ? Seconds(from) : null, ends is double to ? Seconds(to) : null, genres ?? [], catalog ?? []);

    private static TimeSpan Seconds(double seconds) => TimeSpan.FromTicks((long)Math.Round(seconds * TimeSpan.TicksPerSecond, MidpointRounding.AwayFromZero));
}
