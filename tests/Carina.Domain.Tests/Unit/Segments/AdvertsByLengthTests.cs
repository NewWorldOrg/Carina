using Carina.Domain.Segments;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class AdvertsByLengthTests
{
    private const double Length = 1800;

    private const AdvertRule None = AdvertRule.None;

    private const AdvertRule Run = AdvertRule.Run;

    private const AdvertRule Alone = AdvertRule.Alone;

    [Fact(DisplayName = "BR-CD-014: the stretches from one cut to the next that are as long as an advert and lie beside another such stretch are adverts in a run, every segment inside them with them, and the programme on either side is not")]
    public void StretchesAsLongAsAdvertsSideBySideAreARun()
    {
        BoundaryCandidate[] candidates = [Edge(0), Cut(600), Cut(615), Plain(620), Shallow(624), Cut(630), Cut(690), Cut(1200), Edge(Length)];

        Assert.Equal([None, Run, Run, Run, Run, Run, None, None], Rules(candidates));
    }

    [Theory(DisplayName = "BR-CD-014: a cut between adverts is a candidate that carries a stretch of digital silence, and a silence that carries none ends no advert however deep or long it is, so an advert with such a silence inside it stays whole")]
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

    [Theory(DisplayName = "BR-CD-014: a stretch is as long as an advert when it is a multiple of 15 seconds of at most a minute, within half a second on either side")]
    [InlineData(14.4, false)]
    [InlineData(14.5, true)]
    [InlineData(15.5, true)]
    [InlineData(15.6, false)]
    [InlineData(29.5, true)]
    [InlineData(31, false)]
    [InlineData(45, true)]
    [InlineData(59.4, false)]
    [InlineData(30.5, true)]
    [InlineData(30.6, false)]
    [InlineData(75, false)]
    [InlineData(90, false)]
    public void AnAdvertIsAMultipleOfFifteenSecondsUpToAMinute(double seconds, bool advert)
    {
        BoundaryCandidate[] candidates = [Edge(0), Cut(600), Cut(615), Cut(615 + seconds), Edge(Length)];

        Assert.Equal(advert ? Run : None, Rules(candidates)[2]);
        Assert.Equal(advert, AdvertsByLength.IsAsLongAsAnAdvert(candidates[2], candidates[3]));
    }

    [Theory(DisplayName = "BR-CD-014: a stretch is as long as an advert when it is so from the middle of the digital silence at its head to the middle of the one at its tail, or from the end of the one to the end of the other, and the starts of the silences and their far edges measure nothing")]
    [InlineData(30, 0.6, 0.6, true)]
    [InlineData(29, 0.6, 2.6, true)]
    [InlineData(28.5, 0.6, 2.6, true)]
    [InlineData(28.4, 0.6, 2.6, false)]
    [InlineData(29.5, 0.6, 2.6, true)]
    [InlineData(30.5, 0.6, 2.6, true)]
    [InlineData(31, 0.6, 2.6, false)]
    [InlineData(31, 2.4, 0.6, true)]
    [InlineData(31.4, 2.4, 0.6, true)]
    [InlineData(31.5, 2.4, 0.6, false)]
    [InlineData(29, 2.4, 0.6, false)]
    [InlineData(29.2, 0.6, 4.2, false)]
    [InlineData(74, 0.6, 2.6, false)]
    public void AStretchIsMeasuredBetweenTheMiddlesOrBetweenTheEndsOfItsSilences(double apart, double head, double tail, bool advert)
    {
        BoundaryCandidate[] candidates = [Edge(0), Cut(585, head), Cut(600, head), Cut(600 + apart, tail), Edge(Length)];

        Assert.Equal(advert, AdvertsByLength.IsAsLongAsAnAdvert(candidates[2], candidates[3]));
        Assert.Equal([None, advert ? Run : Alone, advert ? Run : None, None], Rules(candidates));
    }

    [Fact(DisplayName = "BR-CD-014: adverts between silences of unequal length, each a multiple of 15 seconds from the end of one silence to the end of the next and none between the middles, are a run")]
    public void AdvertsBetweenLongSilencesAreARunByTheEndsOfTheSilences()
    {
        BoundaryCandidate[] candidates = [Edge(0), Over(600, 600.6), Over(627.6, 630.6), Over(644.8, 645.6), Over(673.2, 675.6), Edge(Length)];

        Assert.Equal([None, Run, Run, Run, None], Rules(candidates));
    }

    [Theory(DisplayName = "BR-CD-014: an advert alone is held to the grid between the middles of its silences or between their ends, so a stretch more than a tenth of a second off by both is alone only between silences of a second")]
    [InlineData(600.6, 629.1, 630.3, false)]
    [InlineData(600.6, 629.6, 630.6, true)]
    [InlineData(600.6, 630.1, 630.7, true)]
    [InlineData(600.6, 630.11, 630.71, false)]
    [InlineData(600.6, 629.7, 630.9, true)]
    [InlineData(601, 629.6, 630.6, true)]
    public void AnAdvertAloneIsHeldToTheGridBetweenTheMiddlesOrTheEnds(double headEnds, double tailStarts, double tailEnds, bool advert)
    {
        BoundaryCandidate[] candidates = [Edge(0), Over(600, headEnds), Over(tailStarts, tailEnds), Edge(Length)];

        Assert.True(AdvertsByLength.IsAsLongAsAnAdvert(candidates[1], candidates[2]));
        Assert.Equal([None, advert ? Alone : None, None], Rules(candidates));
    }

    [Theory(DisplayName = "BR-CD-014: beside another, a stretch is as long as an advert too when the picture changes in the digital silence at its head and in the one at its tail a multiple of 15 seconds of at most a minute apart, within 0.15 of a second, wherever in the silences that is")]
    [InlineData(15, 0, true)]
    [InlineData(15, -0.15, true)]
    [InlineData(15, -0.16, false)]
    [InlineData(15, 0.15, true)]
    [InlineData(15, 0.16, false)]
    [InlineData(30, 0, true)]
    [InlineData(45, 0, true)]
    [InlineData(60, 0.15, true)]
    [InlineData(75, 0, false)]
    [InlineData(20, 0, false)]
    public void AStretchIsMeasuredBetweenTheChangesOfThePictureToo(double apart, double off, bool advert)
    {
        BoundaryCandidate[] candidates = [Edge(0), Cut(585), Over(599.7, 600.3), Over(596.6 + apart, 601.4 + apart), Edge(Length)];

        Assert.False(AdvertsByLength.IsAsLongAsAnAdvert(candidates[2], candidates[3]));
        Assert.Equal([None, Alone, None, None], Rules(candidates));
        Assert.Equal([None, advert ? Run : Alone, advert ? Run : None, None], Rules(candidates, 600, 600 + apart + off));
    }

    [Theory(DisplayName = "BR-CD-014: where the picture changes more than once in a digital silence, the strongest change is the one that is measured, and the first of those equally strong")]
    [InlineData(new byte[] { 40, 41, 40 }, new byte[] { 40, 41, 40 }, true)]
    [InlineData(new byte[] { 41, 40, 40 }, new byte[] { 40, 41, 40 }, false)]
    [InlineData(new byte[] { 40, 40, 41 }, new byte[] { 40, 41, 40 }, false)]
    [InlineData(new byte[] { 40, 41, 40 }, new byte[] { 41, 40, 40 }, false)]
    [InlineData(new byte[] { 40, 41, 40 }, new byte[] { 40, 40, 41 }, false)]
    [InlineData(new byte[] { 8, 41, 41 }, new byte[] { 8, 41, 41 }, true)]
    [InlineData(new byte[] { 41, 41, 8 }, new byte[] { 8, 41, 8 }, false)]
    public void TheStrongestChangeInASilenceIsMeasured(byte[] head, byte[] tail, bool advert)
    {
        ArgumentNullException.ThrowIfNull(head);
        ArgumentNullException.ThrowIfNull(tail);

        BoundaryCandidate[] candidates = [Edge(0), Cut(585), Over(599.7, 600.3), Over(611.6, 616.4), Edge(Length)];
        PlacedFrame[] changes =
        [
            Change(598, byte.MaxValue), Change(599.7, head[0]), Change(600, head[1]), Change(600.3, head[2]), Change(607, byte.MaxValue),
            Change(612, tail[0]), Change(615, tail[1]), Change(616.4, tail[2]), Change(617, byte.MaxValue),
        ];

        Assert.Equal([None, advert ? Run : Alone, advert ? Run : None, None], Rules(candidates, changes));
    }

    [Theory(DisplayName = "BR-CD-014: a change of the picture belongs to a digital silence when it lies in it or within 0.05 of a second of it")]
    [InlineData(599.65, 614.65, true)]
    [InlineData(599.64, 614.64, false)]
    [InlineData(600.35, 615.35, true)]
    [InlineData(600.36, 615.36, false)]
    [InlineData(600.3, 611.55, false)]
    [InlineData(596.55, 611.55, false)]
    public void AChangeOutsideTheSilenceMeasuresNothing(double head, double tail, bool advert)
    {
        BoundaryCandidate[] candidates = [Edge(0), Cut(585), Over(599.7, 600.3), Over(611.6, 616.4), Edge(Length)];

        Assert.Equal([None, advert ? Run : Alone, advert ? Run : None, None], Rules(candidates, head, tail));
    }

    [Fact(DisplayName = "BR-CD-014: two stretches side by side that are as long as adverts between the changes of the picture alone are a run, and one with none beside it is nothing, even between silences of a second")]
    public void OnlyARunIsMeasuredBetweenTheChangesOfThePicture()
    {
        BoundaryCandidate[] two = [Edge(0), Over(599.7, 600.3), Over(611.6, 616.4), Over(629.7, 630.3), Edge(Length)];
        BoundaryCandidate[] one = [Edge(0), Over(599.5, 600.5), Over(615.1, 616.1), Edge(Length)];

        Assert.Equal([None, None, None, None], Rules(two));
        Assert.Equal([None, Run, Run, None], Rules(two, 600, 615, 630));
        Assert.Equal([None, None, None, None], Rules(two, 600, 615, 631));
        Assert.Equal([None, None, None], Rules(one, 600.4, 615.4));
    }

    [Fact(DisplayName = "BR-CD-014: a stretch as long as an advert between the changes of the picture alone is the next episode's preview between the same silences as any other")]
    public void APreviewMeasuredBetweenTheChangesOfThePictureIsOneToo()
    {
        BoundaryCandidate[] candidates = [Edge(0), Over(1696, 1700), Over(1711.3, 1713.3), Over(1726.2, 1726.8), Edge(Length)];
        AdvertsByLength adverts = AdvertsByLength.Of(candidates, [Change(1696.5), Change(1711.5), Change(1726.5)], (_, _) => false);

        Assert.Equal([None, None, None, None], Rules(candidates));
        Assert.Equal([None, None, Run, None], Enumerable.Range(0, 4).Select(adverts.RuleOf));
        Assert.Equal([false, true, false, false], Enumerable.Range(0, 4).Select(adverts.IsAPreview));
    }

    [Theory(DisplayName = "BR-CD-014: a stretch as long as an advert after a silence of at least 2.5 seconds and before one of at least 1.3 seconds is the next episode's preview, no advert itself while the adverts beside it stay adverts")]
    [InlineData(3, 2, true)]
    [InlineData(2.5, 1.3, true)]
    [InlineData(2.48, 1.3, false)]
    [InlineData(2.5, 1.28, false)]
    [InlineData(0.5, 2, false)]
    public void WhatLiesBetweenTwoLongSilencesIsThePreview(double head, double tail, bool preview)
    {
        BoundaryCandidate[] candidates = [Edge(0), Cut(1700, head), Plain(1706), Cut(1715, tail), Cut(1730.2, 0.5), Edge(Length)];
        AdvertsByLength adverts = AdvertsByLength.Of(candidates, [], (_, _) => false);
        AdvertRule first = preview ? None : Run;

        Assert.Equal([None, first, first, Run, None], Rules(candidates));
        Assert.Equal([false, preview, preview, false, false], Enumerable.Range(0, 5).Select(adverts.IsAPreview));
        Assert.Equal(preview ? 0 : 1, adverts.Beside(candidates[1], candidates[3]));
        Assert.Equal(1, adverts.Beside(candidates[3], candidates[4]));
    }

    [Fact(DisplayName = "BR-CD-014: whether a stretch is the programme is asked from the middle of a silence to the middle of the next when it is as long as an advert by the silences, and from one change of the picture to the other when it is by those alone")]
    public void TheStretchThatWasMeasuredIsAskedAbout()
    {
        BoundaryCandidate[] candidates = [Edge(0), Cut(585), Over(599.7, 600.3), Over(611.6, 616.4), Over(640, 640.6), Edge(Length)];
        List<(double From, double To)> asked = [];
        AdvertsByLength adverts = AdvertsByLength.Of(
            candidates,
            [Change(585.1), Change(600.1), Change(615.2)],
            (from, to) =>
            {
                asked.Add((from.TotalSeconds, to.TotalSeconds));

                return from == Seconds(600.1);
            });

        Assert.Equal([(585, 600), (600.1, 615.2)], asked);
        Assert.Equal([None, Alone, None, None, None], Enumerable.Range(0, 5).Select(adverts.RuleOf));
    }

    [Fact(DisplayName = "BR-CD-014: a stretch said to be the programme is no advert whatever its length, and lies beside none")]
    public void AStretchSaidToBeTheProgrammeIsNoAdvert()
    {
        BoundaryCandidate[] candidates = [Edge(0), Cut(600), Cut(615), Cut(630.2), Cut(645.4), Edge(Length)];
        AdvertsByLength adverts = AdvertsByLength.Of(candidates, [Change(615), Change(630)], (from, to) => from == Seconds(615) && to == Seconds(630.2));

        Assert.Equal([None, Run, Run, Run, None], Rules(candidates));
        Assert.Equal([None, Alone, None, None, None], Enumerable.Range(0, 5).Select(adverts.RuleOf));
        Assert.Equal(0, adverts.Beside(candidates[2], candidates[3]));
    }

    [Fact(DisplayName = "BR-CD-014: a stretch is measured on the digital silences its two cuts carry, whatever else those candidates took in, so the programme after a run that ends in a nearby shallower silence is no advert")]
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

    [Theory(DisplayName = "BR-CD-014: a stretch as long as an advert with none beside it is an advert alone when it lies within a tenth of a second of the grid, or when the digital silences at both its cuts last from 0.9 to 1.1 seconds, and is nothing otherwise")]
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

    [Theory(DisplayName = "BR-CD-014: a silence of more than five seconds divides the recording and ends no advert")]
    [InlineData(5, Run)]
    [InlineData(5.1, None)]
    public void ALongSilenceEndsNoAdvert(double lasting, AdvertRule beside)
    {
        BoundaryCandidate[] candidates = [Edge(0), Cut(585), Cut(600), Cut(615), Cut(630, lasting), Cut(645), Edge(Length)];

        Assert.Equal([None, Run, Run, beside, beside, None], Rules(candidates));
        Assert.Equal([None, Run, Run, beside, beside, None], Rules(candidates, 585, 600, 615, 630, 645));
        Assert.Equal([None, beside, beside is Run ? Run : Alone, None], Rules([Edge(0), Cut(630, lasting), Cut(645), Cut(660), Edge(Length)], 630, 645, 660));
        Assert.Equal(beside is Run, AdvertsByLength.MayEndAnAdvert(candidates[4]));
        Assert.False(AdvertsByLength.MayEndAnAdvert(Shallow(624)));
    }

    [Fact(DisplayName = "BR-CD-014: a silence that stands for sound that never came divides the recording and ends no advert")]
    public void LostSoundEndsNoAdvert()
    {
        BoundaryCandidate lost = Cut(630);

        lost = lost with { Cut = lost.Cut! with { StandsForLostSound = true } };

        Assert.Equal([None, Run, Run, None, None, None], Rules([Edge(0), Cut(585), Cut(600), Cut(615), lost, Cut(645), Edge(Length)]));
        Assert.Equal([None, Run, Run, None, None, None], Rules([Edge(0), Cut(585), Cut(600), Cut(615), lost, Cut(645), Edge(Length)], 585, 600, 615, 630, 645));
        Assert.Equal([None, None, None, None], Rules([Edge(0), Cut(615), lost, Cut(645), Edge(Length)]));
        Assert.False(AdvertsByLength.MayEndAnAdvert(lost));
    }

    [Theory(DisplayName = "BR-CD-014: two cuts no further apart than candidates are merged, each ending an advert, leave no programme between them, and further apart, or with an advert on one side only, they do")]
    [InlineData(1.5, true)]
    [InlineData(2, true)]
    [InlineData(2.1, false)]
    public void ASliverBetweenTwoAdvertsIsWithThem(double apart, bool advert)
    {
        AdvertRule sliver = advert ? Run : None;

        Assert.Equal([None, Alone, sliver, Alone, None], Rules([Edge(0), Cut(300), Cut(360), Cut(360 + apart), Cut(420 + apart), Edge(Length)]));
        Assert.Equal([None, Run, Run, sliver, Run, Run, None], Rules([Edge(0), Cut(300), Cut(315), Cut(330), Cut(330 + apart), Cut(345 + apart), Cut(360 + apart), Edge(Length)]));
        Assert.Equal([None, Alone, None, None, None], Rules([Edge(0), Cut(300), Cut(360), Cut(361.5), Cut(700), Edge(Length)]));
    }

    private static AdvertRule[] Rules(BoundaryCandidate[] candidates, params double[] changes) => Rules(candidates, [.. changes.Select(at => Change(at))]);

    private static AdvertRule[] Rules(BoundaryCandidate[] candidates, IReadOnlyList<PlacedFrame> changes)
    {
        AdvertsByLength adverts = AdvertsByLength.Of(candidates, changes, (_, _) => false);

        return [.. Enumerable.Range(0, candidates.Length - 1).Select(adverts.RuleOf)];
    }

    private static PlacedFrame Change(double at, byte change = 100) => new(Seconds(at), new FrameLight(128, change));

    private static BoundaryCandidate Edge(double at) => new(Seconds(at), Seconds(at), Seconds(at), BoundaryCue.RecordingEdge, 0, TimeSpan.Zero);

    private static BoundaryCandidate Cut(double at, double lasting = 0.5)
        => new(Seconds(at), Seconds(at), Seconds(at), BoundaryCue.Silence | BoundaryCue.SilentCut | BoundaryCue.AdvertCut, 70, Seconds(lasting))
        {
            Cut = new AdvertCut(Seconds(at), Seconds(lasting)),
        };

    private static BoundaryCandidate Over(double starts, double ends) => Cut((starts + ends) / 2, ends - starts);

    private static BoundaryCandidate Shallow(double at)
        => new(Seconds(at), Seconds(at), Seconds(at), BoundaryCue.Silence | BoundaryCue.SilentCut, 35, Seconds(0.64));

    private static BoundaryCandidate Plain(double at) => new(Seconds(at), Seconds(at), Seconds(at), BoundaryCue.Black, 0, TimeSpan.Zero);

    private static TimeSpan Seconds(double seconds) => TimeSpan.FromTicks((long)Math.Round(seconds * TimeSpan.TicksPerSecond, MidpointRounding.AwayFromZero));
}
