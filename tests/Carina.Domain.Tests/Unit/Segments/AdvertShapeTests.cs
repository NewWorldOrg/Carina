using Carina.Domain.Segments;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class AdvertShapeTests
{
    private const double Length = 1800;

    private const AdvertShapeRule None = AdvertShapeRule.None;

    private const AdvertShapeRule Run = AdvertShapeRule.Run;

    private const AdvertShapeRule Alone = AdvertShapeRule.Alone;

    private const AdvertShapeRule ByTheEdge = AdvertShapeRule.CutByTheEdge;

    [Fact(DisplayName = "BR-CD-007: the stretches from one cut to the next that are as long as an advert and lie beside another such stretch are adverts in a run, every segment inside them with them, and the programme on either side is not")]
    public void StretchesAsLongAsAdvertsSideBySideAreARun()
    {
        BoundaryCandidate[] candidates = [Edge(0), Cut(600), Cut(615), Plain(620), Shallow(624), Cut(630), Cut(690), Cut(1200), Edge(Length)];

        Assert.Equal([None, Run, Run, Run, Run, Run, None, None], Rules(candidates));
    }

    [Theory(DisplayName = "BR-CD-007: a cut between adverts is a candidate that carries a stretch of digital silence, and a silence that carries none ends no advert however deep or long it is, so an advert with such a silence inside it stays whole")]
    [InlineData(BoundaryCue.Silence | BoundaryCue.SilentCut, 0.64, 35)]
    [InlineData(BoundaryCue.Silence | BoundaryCue.SilentCut, 6, 77)]
    [InlineData(BoundaryCue.Silence | BoundaryCue.SilentCut | BoundaryCue.CatalogEdge, 1, 70)]
    [InlineData(BoundaryCue.CatalogEdge, 0, 0)]
    public void ASilenceThatIsNotDigitalEndsNoAdvert(BoundaryCue cues, double lasting, double depth)
    {
        BoundaryCandidate inside = new(Seconds(620), Seconds(620), Seconds(620), cues, depth, Seconds(lasting));

        Assert.Equal([None, Run, Run, Run, Run, None], Rules([Edge(0), Cut(600), Cut(615), inside, Cut(645), Cut(660), Edge(Length)]));
        Assert.Equal([None, Alone, None, None, None, None], Rules([Edge(0), Cut(600), Cut(615), Cut(620), Cut(645.6), Cut(700), Edge(Length)]));
    }

    [Theory(DisplayName = "BR-CD-007: a stretch is as long as an advert when it is a multiple of 15 seconds of at most a minute, within half a second on either side")]
    [InlineData(14.4, false)]
    [InlineData(14.5, true)]
    [InlineData(15.5, true)]
    [InlineData(15.6, false)]
    [InlineData(29.5, true)]
    [InlineData(31, false)]
    [InlineData(45, true)]
    [InlineData(59.4, false)]
    [InlineData(60.5, true)]
    [InlineData(60.6, false)]
    [InlineData(75, false)]
    [InlineData(90, false)]
    public void AnAdvertIsAMultipleOfFifteenSecondsUpToAMinute(double seconds, bool advert)
    {
        BoundaryCandidate[] candidates = [Edge(0), Cut(600), Cut(615), Cut(615 + seconds), Edge(Length)];

        Assert.Equal(advert ? Run : None, Rules(candidates)[2]);
        Assert.Equal(advert, AdvertShape.IsAsLongAsAnAdvert(candidates[2], candidates[3]));
    }

    [Theory(DisplayName = "BR-CD-007: a stretch is as long as an advert when it is so from the middle of the digital silence at its head to the middle of the one at its tail, or from the end of the one to the end of the other, and the starts of the silences and their far edges measure nothing")]
    [InlineData(30, 0.6, 0.6, true)]
    [InlineData(29, 0.6, 2.6, true)]
    [InlineData(28.5, 0.6, 2.6, true)]
    [InlineData(28.4, 0.6, 2.6, false)]
    [InlineData(29.5, 0.6, 2.6, true)]
    [InlineData(30.5, 0.6, 2.6, true)]
    [InlineData(31, 0.6, 2.6, false)]
    [InlineData(31, 2.6, 0.6, true)]
    [InlineData(31.5, 2.6, 0.6, true)]
    [InlineData(31.6, 2.6, 0.6, false)]
    [InlineData(29, 2.6, 0.6, false)]
    [InlineData(29.2, 0.6, 4.2, false)]
    [InlineData(74, 0.6, 2.6, false)]
    public void AStretchIsMeasuredBetweenTheMiddlesOrBetweenTheEndsOfItsSilences(double apart, double head, double tail, bool advert)
    {
        BoundaryCandidate[] candidates = [Edge(0), Cut(585, head), Cut(600, head), Cut(600 + apart, tail), Edge(Length)];

        Assert.Equal(advert, AdvertShape.IsAsLongAsAnAdvert(candidates[2], candidates[3]));
        Assert.Equal([None, advert ? Run : Alone, advert ? Run : None, None], Rules(candidates));
    }

    [Fact(DisplayName = "BR-CD-007: adverts between silences of unequal length, each a multiple of 15 seconds from the end of one silence to the end of the next and none between the middles, are a run")]
    public void AdvertsBetweenLongSilencesAreARunByTheEndsOfTheSilences()
    {
        BoundaryCandidate[] candidates = [Edge(0), Over(600, 600.6), Over(627.6, 630.6), Over(644.8, 645.6), Over(673.2, 675.6), Edge(Length)];

        Assert.Equal([None, Run, Run, Run, None], Rules(candidates));
    }

    [Theory(DisplayName = "BR-CD-007: an advert alone is held to the grid between the middles of its silences alone, so a stretch that is as long as an advert only between the ends of its silences, or more than a tenth of a second off between their middles, is alone only between silences of a second")]
    [InlineData(600.6, 629.1, 630.3, false)]
    [InlineData(600.6, 629.6, 630.6, false)]
    [InlineData(600.6, 629.7, 630.9, true)]
    [InlineData(601, 629.6, 630.6, true)]
    public void AnAdvertAloneIsHeldToTheGridBetweenTheMiddles(double headEnds, double tailStarts, double tailEnds, bool advert)
    {
        BoundaryCandidate[] candidates = [Edge(0), Over(600, headEnds), Over(tailStarts, tailEnds), Edge(Length)];

        Assert.True(AdvertShape.IsAsLongAsAnAdvert(candidates[1], candidates[2]));
        Assert.Equal([None, advert ? Alone : None, None], Rules(candidates));
    }

    [Theory(DisplayName = "BR-CD-007: how far a cut lies from the recording's edge is measured to the middle of its silence, however long the silence is")]
    [InlineData(59.4, 61.4, true)]
    [InlineData(59.6, 61.6, false)]
    [InlineData(60.2, 60.8, true)]
    public void TheEdgeIsMeasuredToTheMiddleOfTheCut(double starts, double ends, bool advert)
    {
        double first = (starts + ends) / 2;
        BoundaryCandidate[] head = [Edge(0), Over(starts, ends), Cut(first + 15), Cut(first + 45), Edge(Length)];
        BoundaryCandidate[] tail = [Edge(0), Cut(Length - first - 45), Cut(Length - first - 15), Over(Length - ends, Length - starts), Edge(Length)];
        AdvertShapeRule edge = advert ? ByTheEdge : None;

        Assert.Equal([edge, Run, Run, None], Rules(head));
        Assert.Equal([None, Run, Run, edge], Rules(tail));
    }

    [Fact(DisplayName = "BR-CD-007: a stretch is measured on the digital silences its two cuts carry, whatever else those candidates took in, so the programme after a run that ends in a nearby shallower silence is no advert")]
    public void AStretchIsMeasuredOnItsCutsOwnSilences()
    {
        BoundaryCandidate tookIn = new(Seconds(630), Seconds(630), Seconds(631.1), BoundaryCue.Silence | BoundaryCue.SilentCut | BoundaryCue.AdvertCut, 49, Seconds(1))
        {
            Cut = new AdvertCut(Seconds(631.9), Seconds(0.56)),
        };
        BoundaryCandidate onTheGrid = tookIn with { Cut = new AdvertCut(Seconds(630), Seconds(0.56)) };

        Assert.Equal([None, Run, Run, None, None], Rules([Edge(0), Cut(570), Cut(585), Cut(600), tookIn, Edge(Length)]));
        Assert.Equal([None, Run, Run, Run, None], Rules([Edge(0), Cut(570), Cut(585), Cut(600), onTheGrid, Edge(Length)]));
    }

    [Theory(DisplayName = "BR-CD-007: a stretch as long as an advert with none beside it is an advert alone when it lies within a tenth of a second of the grid, or when the digital silences at both its cuts last from 0.9 to 1.1 seconds, and is nothing otherwise")]
    [InlineData(30, 0.5, 0.5, true)]
    [InlineData(30.1, 0.5, 0.5, true)]
    [InlineData(30.11, 0.5, 0.5, false)]
    [InlineData(29.9, 0.5, 0.5, true)]
    [InlineData(29.89, 0.5, 0.5, false)]
    [InlineData(60.1, 2, 0.5, true)]
    [InlineData(30.5, 0.9, 1.1, true)]
    [InlineData(29.5, 1.1, 0.9, true)]
    [InlineData(30.5, 0.89, 1, false)]
    [InlineData(30.5, 1, 1.11, false)]
    [InlineData(30.5, 1, 0.5, false)]
    [InlineData(30.6, 1, 1, false)]
    [InlineData(75, 1, 1, false)]
    public void AnAdvertAloneLiesOnTheGridOrBetweenSilencesOfASecond(double seconds, double head, double tail, bool advert)
    {
        BoundaryCandidate[] candidates = [Edge(0), Cut(600, head), Cut(600 + seconds, tail), Edge(Length)];

        Assert.Equal([None, advert ? Alone : None, None], Rules(candidates));
    }

    [Theory(DisplayName = "BR-CD-007: what lies between the recording's start and its first cut is an advert cut by the edge when the stretch after that cut is an advert by its shape and it is no longer than the longest advert and half a second, however many segments it holds")]
    [InlineData(7, true)]
    [InlineData(60.5, true)]
    [InlineData(60.6, false)]
    [InlineData(300, false)]
    public void AnAdvertCutByTheStartIsAnAdvert(double first, bool advert)
    {
        BoundaryCandidate[] candidates = [Edge(0), Plain(3), Cut(first), Cut(first + 15), Cut(first + 45), Edge(Length)];
        AdvertShapeRule edge = advert ? ByTheEdge : None;

        Assert.Equal([edge, edge, Run, Run, None], Rules(candidates));
    }

    [Theory(DisplayName = "BR-CD-007: what lies between the last cut and the recording's end is an advert cut by the edge on the same terms")]
    [InlineData(7, true)]
    [InlineData(60.5, true)]
    [InlineData(60.6, false)]
    [InlineData(300, false)]
    public void AnAdvertCutByTheEndIsAnAdvert(double last, bool advert)
    {
        BoundaryCandidate[] candidates = [Edge(0), Cut(Length - last - 45), Cut(Length - last - 15), Cut(Length - last), Plain(Length - 3), Edge(Length)];
        AdvertShapeRule edge = advert ? ByTheEdge : None;

        Assert.Equal([None, Run, Run, edge, edge], Rules(candidates));
    }

    [Fact(DisplayName = "BR-CD-007: what the recording's edge cut is an advert beside an advert alone as beside a run, and is nothing beside a stretch that is no advert, nor before a first candidate that is not the recording's edge")]
    public void WhatTheEdgeCutIsAnAdvertBesideAnyAdvert()
    {
        Assert.Equal([ByTheEdge, Alone, None], Rules([Edge(0), Cut(7), Cut(37), Edge(Length)]));
        Assert.Equal([None, Alone, ByTheEdge], Rules([Edge(0), Cut(Length - 28), Cut(Length - 13), Edge(Length)]));
        Assert.Equal([None, None, Run, Run, None], Rules([Edge(0), Cut(7), Cut(307), Cut(322), Cut(337), Edge(Length)]));
        Assert.Equal([None, None, None], Rules([Edge(0), Cut(7), Cut(37.3), Edge(Length)]));
        Assert.Equal([None, Run, Run, None], Rules([Plain(0), Cut(7), Cut(22), Cut(37), Edge(Length)]));
        Assert.Equal([None, Run, Run, None], Rules([Edge(0), Cut(Length - 37), Cut(Length - 22), Cut(Length - 7), Plain(Length)]));
    }

    [Fact(DisplayName = "BR-CD-007: a recording's edge that took in a cut ends an advert as any cut does, measured from the middle of that cut's silence, and what it leaves short of an advert's length is still cut by the edge")]
    public void AnEdgeThatIsACutEndsAnAdvert()
    {
        BoundaryCandidate start = Edge(0) with { Cues = BoundaryCue.RecordingEdge | BoundaryCue.AdvertCut, Cut = new AdvertCut(Seconds(0.3), Seconds(0.6)) };

        Assert.Equal([Run, Run, None], Rules([start, Cut(15.7), Cut(30.7), Edge(Length)]));
        Assert.Equal([ByTheEdge, Run, Run, None], Rules([start, Cut(7), Cut(22), Cut(37), Edge(Length)]));
    }

    [Theory(DisplayName = "BR-CD-007: two cuts no further apart than candidates are merged, each ending an advert, leave no programme between them, and further apart, or with an advert on one side only, they do")]
    [InlineData(1.5, true)]
    [InlineData(2, true)]
    [InlineData(2.1, false)]
    public void ASliverBetweenTwoAdvertsIsWithThem(double apart, bool advert)
    {
        AdvertShapeRule sliver = advert ? Run : None;

        Assert.Equal([None, Alone, sliver, Alone, None], Rules([Edge(0), Cut(300), Cut(360), Cut(360 + apart), Cut(420 + apart), Edge(Length)]));
        Assert.Equal([None, Run, Run, sliver, Run, Run, None], Rules([Edge(0), Cut(300), Cut(315), Cut(330), Cut(330 + apart), Cut(345 + apart), Cut(360 + apart), Edge(Length)]));
        Assert.Equal([None, Alone, None, None, None], Rules([Edge(0), Cut(300), Cut(360), Cut(361.5), Cut(700), Edge(Length)]));
    }

    [Fact(DisplayName = "BR-CD-007: a run of segments is decided by its shape only when every one of them is, and with no cut at all nothing is")]
    public void ARunOfSegmentsIsDecidedWhenEveryOneIs()
    {
        AdvertShape shape = AdvertShape.Of([Edge(0), Cut(600), Cut(615), Plain(620), Cut(630), Edge(Length)]);

        Assert.Equal(Run, shape.RuleOver(1, 3));
        Assert.Equal(None, shape.RuleOver(0, 3));
        Assert.Equal(None, shape.RuleOver(3, 4));
        Assert.Equal([None, None], Rules([Edge(0), Plain(600), Edge(Length)]));
        Assert.Equal([None], Rules([Edge(0), Edge(Length)]));
    }

    private static AdvertShapeRule[] Rules(BoundaryCandidate[] candidates)
    {
        AdvertShape shape = AdvertShape.Of(candidates);

        return [.. Enumerable.Range(0, candidates.Length - 1).Select(shape.RuleOf)];
    }

    private static BoundaryCandidate Edge(double at) => new(Seconds(at), Seconds(at), Seconds(at), BoundaryCue.RecordingEdge, 0, TimeSpan.Zero);

    private static BoundaryCandidate Cut(double at, double lasting = 0.5)
        => new(Seconds(at), Seconds(at), Seconds(at), BoundaryCue.Silence | BoundaryCue.SilentCut | BoundaryCue.AdvertCut, 70, Seconds(lasting))
        {
            Cut = new AdvertCut(Seconds(at), Seconds(lasting)),
        };

    private static BoundaryCandidate Over(double starts, double ends) => Cut((starts + ends) / 2, ends - starts);

    private static BoundaryCandidate Shallow(double at)
        => new(Seconds(at), Seconds(at), Seconds(at), BoundaryCue.Silence | BoundaryCue.SilentCut, 35, Seconds(0.64));

    private static BoundaryCandidate Plain(double at) => new(Seconds(at), Seconds(at), Seconds(at), BoundaryCue.LogoChange, 0, TimeSpan.Zero);

    private static TimeSpan Seconds(double seconds) => TimeSpan.FromTicks((long)Math.Round(seconds * TimeSpan.TicksPerSecond, MidpointRounding.AwayFromZero));
}
