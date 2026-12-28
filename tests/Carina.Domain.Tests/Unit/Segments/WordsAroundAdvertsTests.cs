using Carina.Domain.Segments;

using static Carina.Domain.Segments.PlaceToHearReason;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class WordsAroundAdvertsTests
{
    private const double Length = 1800;

    private const string Own = "星空探偵団";

    private const string Next = "海辺食堂";

    private const string Announcing = "次回の星空探偵団もお楽しみに";

    private const string Naming = "このあとは海辺食堂";

    private const AdvertRule None = AdvertRule.None;

    private const AdvertRule Run = AdvertRule.Run;

    private const AdvertRule Announces = AdvertRule.AnnouncesTheNextEpisode;

    private const AdvertRule Names = AdvertRule.NamesTheNextProgramme;

    private static readonly BoundaryCandidate[] AtTheEnd = [Edge(0), Cut(1500), Cut(1620), Cut(1635), Cut(1650), Cut(1658), Cut(1700), Edge(Length)];

    [Fact(DisplayName = "BR-CD-020, BR-CD-032: the numbers a place to hear is chosen by belong to the version of the rules")]
    public void TheNumbersBelongToTheVersion()
    {
        Assert.Equal(7, SegmentRules.Version);
        Assert.Equal([3, 65, 300, 300, 0.1], new[] { WordsAroundAdverts.Shortest, WordsAroundAdverts.Longest, WordsAroundAdverts.AfterTheStart, WordsAroundAdverts.BeforeTheEnd, HeardPlace.SameWithin }.Select(length => length.TotalSeconds));
        Assert.Equal((3, 2), (ProgrammeNames.LongEnough, ProgrammeNames.EnoughWords));
        Assert.Equal(["次回の", "次回は", "次回も", "また次回", "また来週", "お楽しみに", "お話をお送り"], ProgrammeNames.NextEpisode);
        Assert.Equal(["発売", "円", "ブルーレイ", "dvd", "公開", "劇場", "検索", "cm", "配信中"], ProgrammeNames.Selling);
        Assert.Equal((60.5, 120.5), (LongAdverts.LongerThan.TotalSeconds, LongAdverts.Longest.TotalSeconds));
        Assert.Equal("スポンサーの提供で", AdvertSayings.Sponsors);
        Assert.Equal("[0-9千万億]円", AdvertSayings.PriceTold);
        Assert.Equal("(?<![0-9])0(?:120|570|800)の?[0-9]{3}|フリーダイヤル|フリーコール", AdvertSayings.WayToCall);
    }

    [Fact(DisplayName = "BR-CD-032: heard are the adverts near the end and, where the next programme is known, one place on either side of adverts")]
    public void TheAdvertsNearTheEndAndWhatLiesBesideThemAreHeard()
    {
        BoundaryCandidate[] candidates = [Edge(0), Cut(560), Cut(600), Cut(615), Cut(630), Cut(638), Cut(660), .. AtTheEnd[1..]];

        Assert.Equal([(1620, 1635, InAdverts), (1635, 1650, InAdverts)], Places(candidates, next: null));
        Assert.Equal(
            [(560, 600, BesideAdverts), (630, 638, BesideAdverts), (1620, 1635, InAdverts), (1635, 1650, InAdverts), (1650, 1658, BesideAdverts)],
            Places(candidates));
    }

    [Theory(DisplayName = "BR-CD-032: an advert is heard when it starts later than 300 seconds before the guide's end, or before the recording's end where the guide tells none")]
    [InlineData(1919.9, 2)]
    [InlineData(1920.0, 1)]
    [InlineData(1934.9, 1)]
    [InlineData(1935.0, 0)]
    [InlineData(null, 2)]
    public void AnAdvertIsHeardNearTheEnd(double? guideEnds, int heard)
        => Assert.Equal(heard, Places(AtTheEnd, next: null, ends: guideEnds).Count);

    [Theory(DisplayName = "BR-CD-032: where the guide tells no end the 300 seconds are counted from the recording's")]
    [InlineData(1919.9, 2)]
    [InlineData(1920, 1)]
    [InlineData(1935, 0)]
    public void WithoutAGuideTheRecordingsEndCounts(double length, int heard)
        => Assert.Equal(heard, Places([.. AtTheEnd[..^1], Edge(length)], next: null).Count);

    [Theory(DisplayName = "BR-CD-032: an advert is heard too when it starts within 300 seconds of the programme's start, or of the recording's where the start is not known")]
    [InlineData(299.9, null, 2)]
    [InlineData(300, null, 1)]
    [InlineData(315, null, 0)]
    [InlineData(331.6, 30.0, 2)]
    [InlineData(331.7, 30.0, 1)]
    [InlineData(346.7, 30.0, 0)]
    public void AnAdvertIsHeardNearTheStart(double first, double? guideStarts, int heard)
    {
        BoundaryCandidate[] candidates = [Edge(0), Cut(15), Cut(31.7), Cut(first - 15), Cut(first), Cut(first + 15), Edge(Length)];

        Assert.Equal(heard, Places(candidates, next: null, starts: guideStarts).Count(place => place.Reason is InAdvertsAtTheStart && place.Starts > 100));
    }

    [Fact(DisplayName = "BR-CD-033, BR-CD-035: near the start thanks to the sponsors are given back to the programme, and a next episode announced there is not")]
    public void OnlyThanksAreGivenBackNearTheStart()
    {
        BoundaryCandidate[] candidates = [Edge(0), Cut(60), Cut(75), Cut(90), Cut(105), Edge(Length)];

        Assert.Equal([(60, 75, InAdvertsAtTheStart), (75, 90, InAdvertsAtTheStart), (90, 105, InAdvertsAtTheStart)], Places(candidates, next: null));
        Assert.Equal(
            [None, Run, AdvertRule.ThanksItsSponsors, Run, None],
            RulesOf(candidates, heard: [Heard(60, 75, Announcing), Heard(75, 90, "ご覧のスポンサーの提供でお送りします")]));
    }

    [Theory(DisplayName = "BR-CD-032: a place to hear is from 3 to 65 seconds long")]
    [InlineData(2.9, false)]
    [InlineData(3, true)]
    [InlineData(65, true)]
    [InlineData(65.1, false)]
    public void APlaceToHearIsOfALength(double seconds, bool heard)
        => Assert.Equal(heard, Places([Edge(0), Cut(1000), Cut(1620), Cut(1635), Cut(1650), Cut(1650 + seconds), Edge(Length)]).Exists(place => place.Reason is BesideAdverts));

    [Fact(DisplayName = "BR-CD-032: a place lies between one silence and the very next, and neither is the recording's edge, longer than 5 seconds or lost sound")]
    public void APlaceLiesBetweenTwoSilences()
    {
        BoundaryCandidate[] byTheEdge = [Edge(0), Cut(40), Cut(55), Cut(70), Edge(110)];
        BoundaryCandidate[] parted = [Edge(0), Cut(1000), Cut(1620), Cut(1635), Cut(1650), Plain(1655), Cut(1658), Edge(Length)];
        BoundaryCandidate[] longSilence = [Edge(0), Cut(1000), Cut(1620), Cut(1635), Cut(1650), Cut(1665, 5.1), Cut(1680), Edge(Length)];
        BoundaryCandidate lost = Cut(1658) with { Cut = Cut(1658).Cut! with { StandsForLostSound = true } };

        Assert.DoesNotContain(Places(byTheEdge), place => place.Reason is BesideAdverts);
        Assert.Contains((1650, 1658, BesideAdverts), Places(parted));
        Assert.DoesNotContain(Places(longSilence), place => place.Starts >= 1650);
        Assert.DoesNotContain(Places([.. AtTheEnd[..5], lost, .. AtTheEnd[6..]]), place => place.Starts >= 1650);
    }

    [Fact(DisplayName = "BR-CD-032: nothing before the programme starts is heard, nor what lies beside it in the programme")]
    public void NothingBeforeTheProgrammeIsHeard()
    {
        BoundaryCandidate[] candidates = [Edge(0), Cut(15), Cut(31.7), Cut(50), Cut(100), Cut(115), Cut(130), Cut(138), Edge(200)];

        Assert.Equal(
            [(50, 100, BesideAdverts), (100, 115, InAdverts), (115, 130, InAdverts), (130, 138, BesideAdverts)],
            Places(candidates, starts: 30));
    }

    [Fact(DisplayName = "BR-CD-032, BR-CD-034: a preview of the next episode is neither an advert nor a place beside one")]
    public void APreviewIsNotHeard()
        => Assert.Equal(
            [(1598, 1620, BesideAdverts), (1620, 1635, InAdverts), (1635, 1650, InAdverts)],
            Places([Edge(0), Cut(1598), Cut(1620), Cut(1635), Cut(1650, 2.6), Cut(1665, 1.4), Cut(1673), Edge(Length)]));

    [Fact(DisplayName = "BR-CD-032: what was heard changes nothing of what is to be heard")]
    public void WhatWasHeardChangesNoPlace()
        => Assert.Equal(Places(AtTheEnd), Places(AtTheEnd, heard: [Heard(1620, 1635, Announcing), Heard(1650, 1658, Naming)]));

    [Fact(DisplayName = "BR-CD-033: a place in adverts where the programme announces its next episode is given back to it, and the adverts beside it stay")]
    public void ANextEpisodeAnnouncedIsGivenBack()
    {
        AdvertRules rules = Ruled(AtTheEnd, heard: [Heard(1635, 1650, Announcing)]);

        Assert.Equal([None, None, Run, Announces, None, None, None], RulesOf(rules, AtTheEnd.Length - 1));
        Assert.Equal([(1620, 1635)], Seconds(rules.Stretches));
        Assert.Equal([(1620, 1635)], Seconds(rules.Adverts));
    }

    [Theory(DisplayName = "BR-CD-038: a next episode announced in words, and thanks to the sponsors, are told as what the programme announces")]
    [InlineData(Announcing)]
    [InlineData("ご覧のスポンサーの提供でお送りしました")]
    public void WhatTheWordsGiveBackIsAnnounced(string text)
    {
        Assert.Equal([(1635, 1650)], Seconds(Ruled(AtTheEnd, heard: [Heard(1635, 1650, text)]).Announcements));
        Assert.Empty(Ruled(AtTheEnd).Announcements);
    }

    [Fact(DisplayName = "BR-CD-035: a place in adverts where the programme thanks its sponsors is given back to it, and the adverts beside it stay")]
    public void ThanksToTheSponsorsAreGivenBack()
    {
        AdvertRules rules = Ruled(AtTheEnd, heard: [Heard(1620, 1635, "この番組はご覧のスポンサーの提供でお送りしました"), Heard(1650, 1658, "ご覧のスポンサーの提供で")]);

        Assert.Equal([None, None, AdvertRule.ThanksItsSponsors, Run, None, None, None], RulesOf(rules, AtTheEnd.Length - 1));
        Assert.Equal([(1635, 1650)], Seconds(rules.Stretches));
        Assert.Equal([(1635, 1650)], Seconds(rules.Adverts));
    }

    [Fact(DisplayName = "BR-CD-033: adverts long before the end stay adverts, whatever was heard in them")]
    public void AdvertsLongBeforeTheEndStay()
        => Assert.Equal(
            [None, Run, Run, None],
            RulesOf([Edge(0), Cut(600), Cut(615), Cut(630), Edge(Length)], heard: [Heard(600, 615, Announcing), Heard(615, 630, Announcing)]));

    [Fact(DisplayName = "BR-CD-034: a place right beside adverts where the next programme is named is with them")]
    public void ANextProgrammeNamedBesideAdvertsIsWithThem()
    {
        AdvertRules rules = Ruled(AtTheEnd, heard: [Heard(1650, 1658, Naming)]);

        Assert.Equal([None, None, Run, Run, Names, None, None], RulesOf(rules, AtTheEnd.Length - 1));
        Assert.Equal([(1620, 1658)], Seconds(rules.Stretches));
    }

    [Fact(DisplayName = "BR-CD-032, BR-CD-034: letters common in the guide name no next programme, and change no place to be heard")]
    public void CommonLettersNameNoNextProgramme()
    {
        SegmentContext context = Context(Next, null, null, [Heard(1650, 1658, Naming)]) with { CommonPairs = CommonLetterPairs.Of([Next, $"{Next}の夏", $"{Next}の冬"]) };
        AdvertRules rules = AdvertRules.Of(AtTheEnd, new SyntheticReadings(Length).Evidence(), context);

        Assert.Equal([None, None, Run, Run, None, None, None], RulesOf(rules, AtTheEnd.Length - 1));
        Assert.Equal(Ruled(AtTheEnd).PlacesToHear, rules.PlacesToHear);
    }

    [Fact(DisplayName = "BR-CD-034: nothing is asked again beside a place the words added")]
    public void NothingIsAskedBesideWhatTheWordsAdded()
        => Assert.Equal(
            [None, None, Run, Run, Names, None, None],
            RulesOf(AtTheEnd, heard: [Heard(1650, 1658, Naming), Heard(1658, 1700, Naming)]));

    [Fact(DisplayName = "BR-CD-034: a place that lay beside adverts given back to the programme lies beside none")]
    public void APlaceBesideWhatWasGivenBackIsBesideNone()
        => Assert.Equal(
            [None, None, Run, Announces, None, None, None],
            RulesOf(AtTheEnd, heard: [Heard(1635, 1650, Announcing), Heard(1650, 1658, Naming)]));

    [Fact(DisplayName = "BR-CD-033, BR-CD-034: in adverts the next programme's name decides nothing, and beside them neither does the next episode")]
    public void EachRuleAsksOfItsOwnPlaces()
        => Assert.Equal(
            [None, None, Run, Run, None, None, None],
            RulesOf(AtTheEnd, heard: [Heard(1620, 1635, Naming), Heard(1650, 1658, Announcing)]));

    [Fact(DisplayName = "BR-CD-032: words heard elsewhere, no words, and no next programme leave the adverts as they were")]
    public void WithoutWordsNothingChanges()
    {
        AdvertRule[] before = [None, None, Run, Run, None, None, None];

        Assert.Equal(before, RulesOf(AtTheEnd));
        Assert.Equal(before, RulesOf(AtTheEnd, heard: [Heard(1650, 1658, string.Empty), Heard(1635, 1651, Announcing)]));
        Assert.Equal(before, RulesOf(AtTheEnd, next: null, heard: [Heard(1650, 1658, Naming)]));
    }

    [Fact(DisplayName = "BR-CD-032: of two hearings of one place the nearer tells its words")]
    public void TheNearerHearingTells()
    {
        SegmentContext context = Context(Next, null, null, [new HeardPlace(At(1620.05), At(1635), "遠い"), new HeardPlace(At(1620), At(1635), "近い")]);

        Assert.Equal("近い", context.TextAt(new PlaceToHear(At(1620), At(1635), InAdverts)));
        Assert.Equal(string.Empty, context.TextAt(new PlaceToHear(At(1700), At(1710), InAdverts)));
    }

    private static List<(double Starts, double Ends, PlaceToHearReason Reason)> Places(BoundaryCandidate[] candidates, string? next = Next, double? starts = null, double? ends = null, HeardPlace[]? heard = null)
        => [.. Ruled(candidates, next, starts, ends, heard).PlacesToHear.Select(place => (place.Starts.TotalSeconds, place.Ends.TotalSeconds, place.Reason))];

    private static AdvertRule[] RulesOf(BoundaryCandidate[] candidates, string? next = Next, HeardPlace[]? heard = null) => RulesOf(Ruled(candidates, next, heard: heard), candidates.Length - 1);

    private static AdvertRule[] RulesOf(AdvertRules rules, int pieces) => [.. Enumerable.Range(0, pieces).Select(rules.RuleOf)];

    private static AdvertRules Ruled(BoundaryCandidate[] candidates, string? next = Next, double? starts = null, double? ends = null, HeardPlace[]? heard = null)
        => AdvertRules.Of(candidates, new SyntheticReadings(candidates[^1].At.TotalSeconds).Evidence(), Context(next, starts, ends, heard ?? []));

    private static (double Starts, double Ends)[] Seconds(IReadOnlyList<AdvertStretch> stretches) => [.. stretches.Select(stretch => (stretch.Starts.TotalSeconds, stretch.Ends.TotalSeconds))];

    private static SegmentContext Context(string? next, double? starts, double? ends, HeardPlace[] heard)
        => new(starts is { } from ? At(from) : null, ends is { } to ? At(to) : null, [], [])
        {
            ProgrammeName = Own,
            NextProgrammeName = next,
            Heard = heard,
        };

    private static HeardPlace Heard(double starts, double ends, string text) => new(At(starts), At(ends), text);

    private static BoundaryCandidate Edge(double at) => new(At(at), BoundaryCue.RecordingEdge);

    private static BoundaryCandidate Plain(double at) => new(At(at), BoundaryCue.Black);

    private static BoundaryCandidate Cut(double at, double lasting = 0.5)
        => new(At(at), BoundaryCue.Silence | BoundaryCue.SilentCut | BoundaryCue.AdvertCut)
        {
            Cut = new AdvertCut(At(at), At(lasting)),
        };

    private static TimeSpan At(double seconds) => TimeSpan.FromTicks((long)Math.Round(seconds * TimeSpan.TicksPerSecond, MidpointRounding.AwayFromZero));
}
