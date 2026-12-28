using Carina.Domain.Segments;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class SponsorScreensTests
{
    private const double Length = 1800;

    private const AdvertRule None = AdvertRule.None;

    private const AdvertRule Run = AdvertRule.Run;

    private const AdvertRule Shows = AdvertRule.ShowsItsSponsors;

    private static readonly BoundaryCandidate[] Adverts = [Edge(0), Cut(900), Cut(915), Cut(930), Cut(945), Cut(1000), Edge(Length)];

    [Fact(DisplayName = "BR-CD-020, BR-CD-037: the numbers a sponsor screen is chosen and read by belong to the version of the rules")]
    public void TheNumbersBelongToTheVersion()
    {
        Assert.Equal((7, 1), (SegmentRules.Version, SponsorLetters.Version));
        Assert.Equal((3, 20.5), (SponsorScreens.Shortest.TotalSeconds, SponsorScreens.Longest.TotalSeconds));
        Assert.Equal((2, 0.5f, 3), (SponsorLetters.LowestRank, SponsorLettersSearch.LeastLikeness, SponsorLettersPlace.SameWithin));
        Assert.Equal(14, (int)Shows);
    }

    [Fact(DisplayName = "BR-CD-037: every place in the adverts is looked at, wherever it lies, and nothing beside them is")]
    public void TheAdvertsAreLookedAt()
        => Assert.Equal([(900, 915), (915, 930), (930, 945)], Places(Adverts));

    [Theory(DisplayName = "BR-CD-037: a place looked at is from 3 to 20.5 seconds long")]
    [InlineData(2.9, false)]
    [InlineData(3, true)]
    [InlineData(15, true)]
    [InlineData(20.5, true)]
    [InlineData(20.6, false)]
    public void APlaceLookedAtIsOfALength(double seconds, bool looked)
    {
        BoundaryCandidate[] candidates = [Edge(0), Cut(900), Cut(900 + seconds), Edge(Length)];

        Assert.Equal(looked, SponsorScreens.Choose(candidates, [None, Run, None], 0).Count is 1);
    }

    [Fact(DisplayName = "BR-CD-037: a place lies between one silence and the very next, and neither is the recording's edge or lost sound")]
    public void APlaceLiesBetweenTwoSilences()
    {
        BoundaryCandidate lost = Cut(915) with { Cut = Cut(915).Cut! with { StandsForLostSound = true } };

        Assert.Equal([(1, 3)], Chosen([Edge(0), Cut(900), Plain(910), Cut(915), Edge(Length)], [None, Run, Run, None]));
        Assert.Empty(Chosen([Edge(0), Cut(900), Plain(910), Cut(915), Edge(Length)], [None, Run, None, None]));
        Assert.Empty(Chosen([Edge(0), Cut(900), lost, Edge(Length)], [None, Run, None]));
        Assert.Empty(Chosen([Edge(0), Cut(15), Edge(30)], [Run, Run]));
    }

    [Fact(DisplayName = "BR-CD-037: nothing before the programme starts is looked at")]
    public void NothingBeforeTheProgrammeIsLookedAt()
        => Assert.Equal([(2, 3)], Chosen([Edge(0), Cut(15), Cut(30), Cut(45), Edge(Length)], [Run, Run, Run, None], 2));

    [Fact(DisplayName = "BR-CD-037: a place in the adverts that shows the letters of the sponsors is given back to the programme, and the adverts beside it stay")]
    public void ASponsorScreenIsGivenBack()
    {
        AdvertRules rules = Ruled(Adverts, [Seen(915, 930, true), Seen(930, 945, false)]);

        Assert.Equal([None, Run, Shows, Run, None, None], RulesOf(rules));
        Assert.Equal([(900, 915), (930, 945)], rules.Stretches.Select(stretch => (stretch.Starts.TotalSeconds, stretch.Ends.TotalSeconds)));
        Assert.Equal(rules.Stretches, rules.Adverts);
        Assert.Equal([(915, 930)], rules.Announcements.Select(stretch => (stretch.Starts.TotalSeconds, stretch.Ends.TotalSeconds)));
    }

    [Fact(DisplayName = "BR-CD-037: the letters of the sponsors outside the adverts, or in another place, make nothing an advert and give nothing back")]
    public void TheLettersMakeNothingAnAdvert()
        => Assert.Equal(RulesOf(Ruled(Adverts, [])), RulesOf(Ruled(Adverts, [Seen(945, 1000, true), Seen(0, 900, true), Seen(915, 931, true)])));

    [Fact(DisplayName = "BR-CD-037: what was seen changes nothing of what is to be looked at or heard")]
    public void WhatWasSeenChangesNoPlace()
    {
        AdvertRules before = Ruled(Adverts, []);
        AdvertRules after = Ruled(Adverts, [Seen(900, 915, true), Seen(915, 930, true)]);

        Assert.Equal((before.PlacesToSee, before.PlacesToHear), (after.PlacesToSee, after.PlacesToHear), Same);
    }

    [Fact(DisplayName = "BR-CD-034, BR-CD-037: a place that lay beside a sponsor screen given back lies beside no advert")]
    public void APlaceBesideASponsorScreenIsBesideNoAdvert()
    {
        BoundaryCandidate[] candidates = [Edge(0), Cut(1500), Cut(1620), Cut(1635), Cut(1650), Cut(1658), Cut(1700), Edge(Length)];
        SegmentContext context = new(null, null, [], [])
        {
            NextProgrammeName = "海辺食堂",
            Heard = [new HeardPlace(At(1650), At(1658), "このあとは海辺食堂")],
        };

        Assert.Equal(AdvertRule.NamesTheNextProgramme, Ruled(candidates, context).RuleOf(4));
        Assert.Equal([Run, Shows, None], Enumerable.Range(2, 3).Select(Ruled(candidates, context with { Seen = [Seen(1635, 1650, true)] }).RuleOf));
    }

    [Fact(DisplayName = "BR-CD-037: of two looks at one place the nearer tells, and of two as near the first")]
    public void TheNearerLookTells()
    {
        SegmentContext context = new(null, null, [], []) { Seen = [Seen(900.05, 915, false), Seen(900, 915, true), Seen(900, 915, false)] };

        Assert.True(context.ShowsSponsorsAt(new PlaceToSee(At(900), At(915))));
        Assert.True(context.WithoutOtherEpisodes().ShowsSponsorsAt(new PlaceToSee(At(900), At(915))));
        Assert.False(context.ShowsSponsorsAt(new PlaceToSee(At(900), At(916))));
    }

    private static bool Same((IReadOnlyList<PlaceToSee> See, IReadOnlyList<PlaceToHear> Hear) one, (IReadOnlyList<PlaceToSee> See, IReadOnlyList<PlaceToHear> Hear) other)
        => one.See.SequenceEqual(other.See) && one.Hear.SequenceEqual(other.Hear);

    private static (double Starts, double Ends)[] Places(BoundaryCandidate[] candidates)
        => [.. Ruled(candidates, []).PlacesToSee.Select(place => (place.Starts.TotalSeconds, place.Ends.TotalSeconds))];

    private static (int First, int End)[] Chosen(BoundaryCandidate[] candidates, AdvertRule[] rules, int starts = 0)
        => [.. SponsorScreens.Choose(candidates, rules, starts).Select(pieces => (pieces.First, pieces.End))];

    private static AdvertRule[] RulesOf(AdvertRules rules) => [.. Enumerable.Range(0, Adverts.Length - 1).Select(rules.RuleOf)];

    private static AdvertRules Ruled(BoundaryCandidate[] candidates, SeenPlace[] seen) => Ruled(candidates, new SegmentContext(null, null, [], []) { Seen = seen });

    private static AdvertRules Ruled(BoundaryCandidate[] candidates, SegmentContext context) => AdvertRules.Of(candidates, new SyntheticReadings(Length).Evidence(), context);

    private static SeenPlace Seen(double starts, double ends, bool shows) => new(At(starts), At(ends), shows);

    private static BoundaryCandidate Edge(double at) => new(At(at), BoundaryCue.RecordingEdge);

    private static BoundaryCandidate Plain(double at) => new(At(at), BoundaryCue.Black);

    private static BoundaryCandidate Cut(double at)
        => new(At(at), BoundaryCue.Silence | BoundaryCue.SilentCut | BoundaryCue.AdvertCut)
        {
            Cut = new AdvertCut(At(at), At(0.5)),
        };

    private static TimeSpan At(double seconds) => TimeSpan.FromTicks((long)Math.Round(seconds * TimeSpan.TicksPerSecond, MidpointRounding.AwayFromZero));
}
