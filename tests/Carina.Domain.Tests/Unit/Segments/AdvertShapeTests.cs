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

    [Theory(DisplayName = "BR-CD-007: a cut between adverts is a silent cut whose silence lasts half a second or more and lies 40 decibels or more below the silence threshold, and no other candidate ends an advert")]
    [InlineData(BoundaryCue.Silence | BoundaryCue.SilentCut, 0.5, 40, true)]
    [InlineData(BoundaryCue.Silence | BoundaryCue.SilentCut, 0.49, 40, false)]
    [InlineData(BoundaryCue.Silence | BoundaryCue.SilentCut, 0.5, 39.9, false)]
    [InlineData(BoundaryCue.Silence | BoundaryCue.SilentCut, 6, 90, true)]
    [InlineData(BoundaryCue.Silence, 1, 70, false)]
    [InlineData(BoundaryCue.Silence | BoundaryCue.SilentCut | BoundaryCue.CatalogEdge, 1, 70, true)]
    [InlineData(BoundaryCue.CatalogEdge, 0, 0, false)]
    [InlineData(BoundaryCue.RecordingEdge, 0, 0, false)]
    public void ACutIsADeepSilenceOfHalfASecond(BoundaryCue cues, double lasting, double depth, bool cut)
    {
        BoundaryCandidate middle = new(Seconds(615), Seconds(615), Seconds(615), cues, depth, Seconds(lasting));

        Assert.Equal(cut, AdvertShape.IsACut(middle, SegmentThresholds.Initial));
        Assert.Equal(cut ? [None, Run, Run, None] : [None, Alone, Alone, None], Rules([Edge(0), Cut(600), middle, Cut(630), Edge(Length)]));
    }

    [Theory(DisplayName = "BR-CD-007: a stretch is as long as an advert when it is a multiple of 15 seconds of at most a minute, within the tolerance of the grid on either side")]
    [InlineData(13.9, false)]
    [InlineData(14, true)]
    [InlineData(16, true)]
    [InlineData(16.1, false)]
    [InlineData(29, true)]
    [InlineData(45, true)]
    [InlineData(58.9, false)]
    [InlineData(61, true)]
    [InlineData(61.1, false)]
    [InlineData(75, false)]
    [InlineData(90, false)]
    public void AnAdvertIsAMultipleOfFifteenSecondsUpToAMinute(double seconds, bool advert)
    {
        BoundaryCandidate[] candidates = [Edge(0), Cut(600), Cut(615), Cut(615 + seconds), Edge(Length)];

        Assert.Equal(advert ? Run : None, Rules(candidates)[2]);
        Assert.Equal(advert, AdvertShape.IsAsLongAsAnAdvert(candidates[2], candidates[3], Seconds(SegmentThresholds.Initial.GridToleranceSec)));
    }

    [Fact(DisplayName = "BR-CD-007: the tolerance of the grid is the version's own, so a stretch half a second off the grid is an advert under a tolerance of a second and not under one of four tenths")]
    public void TheToleranceIsTheVersionsOwn()
    {
        BoundaryCandidate[] candidates = [Edge(0), Cut(600), Cut(615.5), Cut(631), Edge(Length)];
        SegmentThresholds narrow = new(-50, 0.10, 0.30, 0.4, -3.0, 1, 10, 10);

        Assert.Equal([None, Run, Run, None], Rules(candidates));
        Assert.Equal([None, None, None, None], AllRules(candidates, narrow));
    }

    [Fact(DisplayName = "BR-CD-007: a cut that took in several cuts is measured from any of them, so a stretch is as long as an advert when a multiple of 15 seconds lies between its shortest and its longest")]
    public void AStretchIsMeasuredFromAnyOfTheCutsItsEdgesTookIn()
    {
        BoundaryCandidate wide = new(Seconds(631.8), Seconds(629.9), Seconds(631.8), BoundaryCue.Silence | BoundaryCue.SilentCut, 70, Seconds(1));

        Assert.Equal([None, Run, Run, None], Rules([Edge(0), Cut(600), Cut(615), wide, Edge(Length)]));
        Assert.Equal([None, Alone, None, None], Rules([Edge(0), Cut(600), Cut(615), Cut(631.8), Edge(Length)]));
    }

    [Theory(DisplayName = "BR-CD-007: a stretch as long as an advert with none beside it is an advert alone when it lies within a tenth of a second of the grid, or when the silences at both its cuts last from 0.9 to 1.1 seconds, and is nothing otherwise")]
    [InlineData(30, 0.5, 0.5, true)]
    [InlineData(30.1, 0.5, 0.5, true)]
    [InlineData(30.11, 0.5, 0.5, false)]
    [InlineData(29.9, 0.5, 0.5, true)]
    [InlineData(29.89, 0.5, 0.5, false)]
    [InlineData(60.1, 2, 0.5, true)]
    [InlineData(30.5, 0.9, 1.1, true)]
    [InlineData(29.2, 1.1, 0.9, true)]
    [InlineData(30.5, 0.89, 1, false)]
    [InlineData(30.5, 1, 1.11, false)]
    [InlineData(30.5, 1, 0.5, false)]
    [InlineData(31.1, 1, 1, false)]
    [InlineData(75, 1, 1, false)]
    public void AnAdvertAloneLiesOnTheGridOrBetweenSilencesOfASecond(double seconds, double head, double tail, bool advert)
    {
        BoundaryCandidate[] candidates = [Edge(0), Cut(600, head), Cut(600 + seconds, tail), Edge(Length)];

        Assert.Equal([None, advert ? Alone : None, None], Rules(candidates));
    }

    [Theory(DisplayName = "BR-CD-007: what lies between the recording's start and its first cut is an advert cut by the edge when the stretch after that cut is an advert in a run and it is no longer than the longest advert and the tolerance, however many segments it holds")]
    [InlineData(7, true)]
    [InlineData(61, true)]
    [InlineData(61.1, false)]
    [InlineData(300, false)]
    public void AnAdvertCutByTheStartIsAnAdvert(double first, bool advert)
    {
        BoundaryCandidate[] candidates = [Edge(0), Plain(3), Cut(first), Cut(first + 15), Cut(first + 45), Edge(Length)];
        AdvertShapeRule edge = advert ? ByTheEdge : None;

        Assert.Equal([edge, edge, Run, Run, None], Rules(candidates));
    }

    [Theory(DisplayName = "BR-CD-007: what lies between the last cut and the recording's end is an advert cut by the edge on the same terms")]
    [InlineData(7, true)]
    [InlineData(61, true)]
    [InlineData(61.1, false)]
    [InlineData(300, false)]
    public void AnAdvertCutByTheEndIsAnAdvert(double last, bool advert)
    {
        BoundaryCandidate[] candidates = [Edge(0), Cut(Length - last - 45), Cut(Length - last - 15), Cut(Length - last), Plain(Length - 3), Edge(Length)];
        AdvertShapeRule edge = advert ? ByTheEdge : None;

        Assert.Equal([None, Run, Run, edge, edge], Rules(candidates));
    }

    [Fact(DisplayName = "BR-CD-007: beside an advert alone, or beside a stretch that is no advert, what the recording's edge cut is nothing, and so is what lies before a first candidate that is not the recording's edge")]
    public void WhatTheEdgeCutIsAnAdvertOnlyBesideARun()
    {
        Assert.Equal([None, Alone, None], Rules([Edge(0), Cut(7), Cut(37), Edge(Length)]));
        Assert.Equal([None, None, Run, Run, None], Rules([Edge(0), Cut(7), Cut(307), Cut(322), Cut(337), Edge(Length)]));
        Assert.Equal([None, Run, Run, None], Rules([Plain(0), Cut(7), Cut(22), Cut(37), Edge(Length)]));
        Assert.Equal([None, Run, Run, None], Rules([Edge(0), Cut(Length - 37), Cut(Length - 22), Cut(Length - 7), Plain(Length)]));
    }

    [Fact(DisplayName = "BR-CD-007: a recording's edge that is itself a cut ends an advert as any cut does, and what it leaves short of an advert's length is still cut by the edge")]
    public void AnEdgeThatIsACutEndsAnAdvert()
    {
        BoundaryCandidate start = new(Seconds(0), Seconds(0), Seconds(0), BoundaryCue.RecordingEdge | BoundaryCue.Silence | BoundaryCue.SilentCut, 70, Seconds(1));

        Assert.Equal([Run, Run, None], Rules([start, Cut(15), Cut(30), Edge(Length)]));
        Assert.Equal([ByTheEdge, Run, Run, None], Rules([start, Cut(7), Cut(22), Cut(37), Edge(Length)]));
    }

    [Fact(DisplayName = "BR-CD-007: a run of segments is decided by its shape only when every one of them is, and with no cut at all nothing is")]
    public void ARunOfSegmentsIsDecidedWhenEveryOneIs()
    {
        AdvertShape shape = AdvertShape.Of([Edge(0), Cut(600), Cut(615), Plain(620), Cut(630), Edge(Length)], SegmentThresholds.Initial);

        Assert.Equal(Run, shape.RuleOver(1, 3));
        Assert.Equal(None, shape.RuleOver(0, 3));
        Assert.Equal(None, shape.RuleOver(3, 4));
        Assert.Equal([None, None], Rules([Edge(0), Plain(600), Edge(Length)]));
        Assert.Equal([None], Rules([Edge(0), Edge(Length)]));
    }

    private static AdvertShapeRule[] Rules(BoundaryCandidate[] candidates) => AllRules(candidates, SegmentThresholds.Initial);

    private static AdvertShapeRule[] AllRules(BoundaryCandidate[] candidates, SegmentThresholds thresholds)
    {
        AdvertShape shape = AdvertShape.Of(candidates, thresholds);

        return [.. Enumerable.Range(0, candidates.Length - 1).Select(shape.RuleOf)];
    }

    private static BoundaryCandidate Edge(double at) => new(Seconds(at), Seconds(at), Seconds(at), BoundaryCue.RecordingEdge, 0, TimeSpan.Zero);

    private static BoundaryCandidate Cut(double at, double lasting = 0.5)
        => new(Seconds(at), Seconds(at), Seconds(at), BoundaryCue.Silence | BoundaryCue.SilentCut, 70, Seconds(lasting));

    private static BoundaryCandidate Shallow(double at)
        => new(Seconds(at), Seconds(at), Seconds(at), BoundaryCue.Silence | BoundaryCue.SilentCut, 10, Seconds(0.4));

    private static BoundaryCandidate Plain(double at) => new(Seconds(at), Seconds(at), Seconds(at), BoundaryCue.LogoChange, 0, TimeSpan.Zero);

    private static TimeSpan Seconds(double seconds) => TimeSpan.FromTicks((long)Math.Round(seconds * TimeSpan.TicksPerSecond, MidpointRounding.AwayFromZero));
}
