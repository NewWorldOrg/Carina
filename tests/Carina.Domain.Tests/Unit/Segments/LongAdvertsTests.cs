using Carina.Domain.Programmes;
using Carina.Domain.Segments;

using static Carina.Domain.Tests.Unit.Segments.SyntheticCorners;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class LongAdvertsTests
{
    private const double Length = 1800;

    private const string Selling = "今だけ12,345円。0120-000-000まで";

    private const AdvertRule None = AdvertRule.None;

    private const AdvertRule Run = AdvertRule.Run;

    private const AdvertRule Sells = AdvertRule.SellsByPhone;

    [Theory(DisplayName = "BR-CD-032: what no other rule decides is heard when the logo is gone from it and it is a multiple of 15 seconds, longer than a minute and no longer than two")]
    [InlineData(60, false)]
    [InlineData(74.4, false)]
    [InlineData(74.5, true)]
    [InlineData(90, true)]
    [InlineData(90.5, true)]
    [InlineData(90.6, false)]
    [InlineData(100, false)]
    public void ALongAdvertOnItsOwnIsHeard(double seconds, bool heard)
    {
        AdvertRules rules = Ruled([Cut(900), Cut(900 + seconds)], second => second is < 900 or >= 992);

        Assert.Equal(heard ? [(900, 900 + seconds)] : [], Heard(rules));
    }

    [Theory(DisplayName = "BR-CD-032: two minutes are the longest advert heard on its own, where the genre keeps the length alone from deciding it")]
    [InlineData(120.5, true)]
    [InlineData(120.6, false)]
    [InlineData(135, false)]
    public void TwoMinutesAreTheLongest(double seconds, bool heard)
    {
        AdvertRules rules = Ruled([Cut(900), Cut(900 + seconds)], second => second < 900 || second >= 900 + seconds, genre: 7);

        Assert.Equal(heard ? [(900, 900 + seconds)] : [], Heard(rules));
    }

    [Theory(DisplayName = "BR-CD-032: the logo is gone when it is not seen in at least 85% of the seconds between the silences")]
    [InlineData(13, true)]
    [InlineData(14, false)]
    public void TheLogoIsGoneFromMostOfIt(int seen, bool heard)
        => Assert.Equal(heard ? 1 : 0, Heard(Ruled([Cut(900), Cut(990)], second => second < 900 || second >= 990 - seen)).Length);

    [Fact(DisplayName = "BR-CD-032: silences inside do not part it, the shortest from one silence is heard, and no second is heard twice")]
    public void TheShortestFromOneSilenceIsHeard()
    {
        BoundaryCandidate[] candidates = [Cut(900), Cut(937), Cut(975), Cut(997), Cut(1017)];

        Assert.Equal([(900, 975)], Heard(Ruled(candidates, second => second is < 900 or >= 1017)));
    }

    [Fact(DisplayName = "BR-CD-032: neither a theme nor what lies before the programme is heard as an advert on its own")]
    public void NeitherAThemeNorWhatLiesBeforeIsHeard()
    {
        CatalogHeard theme = new(At(900), At(990), SegmentKind.Opening, 0.9);

        Assert.Empty(Heard(Ruled([Cut(900), Cut(990)], Gone, catalog: [theme])));
        Assert.Empty(Heard(Ruled([Cut(900), Cut(990), Cut(1100)], Gone, starts: 1098.3)));
    }

    [Fact(DisplayName = "BR-CD-036: a long advert on its own is an advert when it sells by phone, and stays with the programme when it does not")]
    public void ALongAdvertSellsByPhone()
    {
        BoundaryCandidate[] candidates = [Cut(900), Cut(937), Cut(990)];

        Assert.Equal([None, Run, Run, Run, None, Sells, Sells, None], RulesOf(candidates, Gone, Said(900, 990, Selling)));
        Assert.Equal([None, Run, Run, Run, None, None, None, None], RulesOf(candidates, Gone, Said(900, 990, "歌声")));
        Assert.Equal([None, Run, Run, Run, None, None, None, None], RulesOf(candidates, Gone));
    }

    [Fact(DisplayName = "BR-CD-036: what lies beside a long advert that sells by phone is looked at again, and the places to hear stay as they were")]
    public void WhatLiesBesideItIsLookedAtAgain()
    {
        BoundaryCandidate[] candidates = [Cut(900), Cut(990), Cut(995)];
        bool Shows(int second) => second is < 900 or >= 995;
        HeardPlace said = Said(900, 990, Selling);

        Assert.Equal([None, Run, Run, Run, None, Sells, AdvertRule.ShortBeside, None], RulesOf(candidates, Shows, said));
        Assert.Equal(Ruled(candidates, Shows).PlacesToHear, Ruled(candidates, Shows, said: said).PlacesToHear);
    }

    private static bool Gone(int second) => second is < 900 or >= 990;

    private static (double Starts, double Ends)[] Heard(AdvertRules rules)
        => [.. rules.PlacesToHear.Where(place => place.Reason is PlaceToHearReason.MayBeALongAdvert).Select(place => (place.Starts.TotalSeconds, place.Ends.TotalSeconds))];

    private static AdvertRule[] RulesOf(BoundaryCandidate[] candidates, Func<int, bool> shows, HeardPlace? said = null)
    {
        AdvertRules rules = Ruled(candidates, shows, said: said);

        return [.. Enumerable.Range(0, candidates.Length + 5).Select(rules.RuleOf)];
    }

    private static AdvertRules Ruled(BoundaryCandidate[] candidates, Func<int, bool> shows, byte genre = 5, IReadOnlyList<CatalogHeard>? catalog = null, double? starts = null, HeardPlace? said = null)
    {
        BoundaryCandidate[] all = [Edge(0), Cut(300), Cut(315), Cut(330), Cut(345), .. candidates, Edge(Length)];
        SegmentEvidence evidence = new SyntheticReadings(Length).Corners(Drawn((int)Length, TopRight, second => shows(second) && second is not (>= 300 and < 345), 1)).Evidence();
        SegmentContext context = new(starts is { } from ? At(from) : null, null, [new ProgrammeGenre(genre, 0)], catalog ?? []) { Heard = said is null ? [] : [said] };

        return AdvertRules.Of(all, evidence, context);
    }

    private static HeardPlace Said(double starts, double ends, string text) => new(At(starts), At(ends), text);

    private static BoundaryCandidate Edge(double at) => new(At(at), BoundaryCue.RecordingEdge);

    private static BoundaryCandidate Cut(double at, double lasting = 0.5)
        => new(At(at), BoundaryCue.Silence | BoundaryCue.SilentCut | BoundaryCue.AdvertCut)
        {
            Cut = new AdvertCut(At(at), At(lasting)),
        };

    private static TimeSpan At(double seconds) => TimeSpan.FromTicks((long)Math.Round(seconds * TimeSpan.TicksPerSecond, MidpointRounding.AwayFromZero));
}
