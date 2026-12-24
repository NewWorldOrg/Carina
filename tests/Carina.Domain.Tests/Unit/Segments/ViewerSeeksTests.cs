using Carina.Domain.Channels;
using Carina.Domain.Segments;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class ViewerSeeksTests
{
    private static readonly DateTime Evening = new(2026, 10, 26, 12, 0, 0, DateTimeKind.Utc);

    private static readonly double[] Pod = [600, 615, 630, 645, 660, 675];

    private static readonly BoundaryCandidate[] AroundThePod =
    [
        Cut(0, BoundaryCue.RecordingEdge),
        Cut(520, BoundaryCue.Silence | BoundaryCue.SilentCut),
        Cut(588, BoundaryCue.Silence),
        .. Pod.Select(at => Cut(at, BoundaryCue.Silence | BoundaryCue.SilentCut)),
        Cut(688, BoundaryCue.Silence | BoundaryCue.SilentCut),
        Cut(1800, BoundaryCue.RecordingEdge),
    ];

    [Theory(DisplayName = "BR-CV-004: the ends of a seek are read as reaching eight seconds either way by the bar and the keys, ten by steps and two by the chapter button")]
    [InlineData(SeekMeans.Bar, 8)]
    [InlineData(SeekMeans.Key, 8)]
    [InlineData(SeekMeans.Step, 10)]
    [InlineData(SeekMeans.Chapter, 2)]
    public void EachMeansReachesItsOwnWay(SeekMeans means, double seconds)
        => Assert.Equal(TimeSpan.FromSeconds(seconds), ViewerSeeks.Reach(means));

    [Fact(DisplayName = "BR-CV-004: steps begun partway into a pod and run past its end are drawn to the cut nearest where they began and to the pod's end, not to the programme's cut after it")]
    public void StepsPastAPodAreDrawnToItsEnd()
    {
        ViewerSeeks read = Read([Forward(SeekMeans.Step, 621, 684)], AroundThePod);

        SeekSpan span = Assert.Single(read.Spans);
        Assert.Equal((Seconds(615), Seconds(675), ViewerSeeks.MostWeight, true), (span.Starts, span.Ends, span.Weight, span.OverAdverts));
    }

    [Fact(DisplayName = "BR-CV-004: a jump by the bar from five seconds before a pod to six after it is drawn to the pod's two ends, past a quieter pause and a cut in the programme")]
    public void AJumpOverAPodIsDrawnToItsEnds()
    {
        ViewerSeeks read = Read([Forward(SeekMeans.Bar, 595, 681)], AroundThePod);

        SeekSpan span = Assert.Single(read.Spans);
        Assert.Equal((Seconds(600), Seconds(675), ViewerSeeks.MostWeight, true), (span.Starts, span.Ends, span.Weight, span.OverAdverts));
    }

    [Fact(DisplayName = "BR-CV-004: of two cuts as strong within reach, the one an advert's length from a cut inside what was passed is taken over the nearer one in the programme")]
    public void TheCutFacingThePodIsTaken()
    {
        BoundaryCandidate[] candidates = [.. AroundThePod.Where(candidate => candidate.At != Seconds(588)), Cut(596, BoundaryCue.Silence | BoundaryCue.SilentCut)];

        ViewerSeeks read = Read([Forward(SeekMeans.Bar, 595, 681)], candidates);

        Assert.Equal(Seconds(600), Assert.Single(read.Spans).Starts);
    }

    [Theory(DisplayName = "BR-CV-004: an end with no cut within reach is drawn in by the reach and the seek weighs less, and one with neither is kept by the stretch between the two drawn in")]
    [InlineData(595, 1300, 600, 1292, ViewerSeeks.OneEndLeftWeight)]
    [InlineData(1000, 1300, 1008, 1292, ViewerSeeks.BothEndsLeftWeight)]
    public void AnEndWithNoCutIsDrawnIn(double from, double to, double starts, double ends, double weight)
    {
        ViewerSeeks read = Read([Forward(SeekMeans.Bar, from, to)], AroundThePod);

        SeekSpan span = Assert.Single(read.Spans);
        Assert.Equal((Seconds(starts), Seconds(ends), weight, false), (span.Starts, span.Ends, span.Weight, span.OverAdverts));
    }

    [Fact(DisplayName = "BR-CV-004: a seek whose start finds no cut but whose landing does keeps the landing and draws the start in")]
    public void OnlyTheLandingIsDrawn()
    {
        ViewerSeeks read = Read([Forward(SeekMeans.Bar, 1000, 1210)], [.. AroundThePod, Cut(1205, BoundaryCue.Silence | BoundaryCue.SilentCut)]);

        SeekSpan span = Assert.Single(read.Spans);
        Assert.Equal((Seconds(1008), Seconds(1205), ViewerSeeks.OneEndLeftWeight), (span.Starts, span.Ends, span.Weight));
    }

    [Theory(DisplayName = "BR-CV-004: a seek that keeps less than ten seconds once its ends are drawn is not used")]
    [InlineData(SeekMeans.Bar, 1000, 1025)]
    [InlineData(SeekMeans.Step, 1000, 1029)]
    [InlineData(SeekMeans.Chapter, 1000, 1009.9)]
    public void ASeekTooShortIsNotUsed(SeekMeans means, double from, double to)
        => Assert.Empty(Read([Forward(means, from, to)], AroundThePod).Spans);

    [Fact(DisplayName = "BR-CV-004: the same stretch passed twice is one, and a seek the viewer came back from within it is not used, ten seconds from where they came back being the programme")]
    public void TheSameStretchIsOneAndComingBackUndoesIt()
    {
        ViewerSeek first = Forward(SeekMeans.Bar, 595, 681);
        ViewerSeek again = new(Evening.AddMinutes(5), SeekAction.Forward, SeekMeans.Step, Seconds(598), Seconds(683));
        ViewerSeek later = new(Evening.AddMinutes(9), SeekAction.Forward, SeekMeans.Bar, Seconds(595), Seconds(681));
        ViewerSeek back = new(Evening.AddMinutes(9).AddSeconds(20), SeekAction.Returned, SeekMeans.Key, Seconds(691), Seconds(640));

        ViewerSeeks twice = Read([first, again], AroundThePod);
        ViewerSeeks cameBack = Read([first, later, back], AroundThePod);

        Assert.Single(twice.Spans);
        Assert.Equal([Seconds(640)], cameBack.CameBackTo);
        Assert.Single(cameBack.Spans);
    }

    [Fact(DisplayName = "BR-CV-004: steps run past a pod and brought back by one step land within the reach of where the steps landed, so the seek stays and nothing is the programme; two steps back come back into it")]
    public void OneStepBackFromStepsPastAPodIsNoComingBack()
    {
        ViewerSeek steps = Forward(SeekMeans.Step, 621, 684);
        ViewerSeek oneBack = new(Evening.AddSeconds(5), SeekAction.Returned, SeekMeans.Key, Seconds(684), Seconds(674));
        ViewerSeek twoBack = new(Evening.AddSeconds(5), SeekAction.Returned, SeekMeans.Key, Seconds(684), Seconds(664));

        ViewerSeeks corrected = Read([steps, oneBack], AroundThePod);
        ViewerSeeks cameBack = Read([steps, twoBack], AroundThePod);

        Assert.Equal((Seconds(615), Seconds(675)), (Assert.Single(corrected.Spans).Starts, corrected.Spans[0].Ends));
        Assert.Empty(corrected.CameBackTo);
        Assert.Empty(cameBack.Spans);
        Assert.Equal([Seconds(664)], cameBack.CameBackTo);
    }

    [Fact(DisplayName = "BR-CV-004: a seek brought back within the reach of a bar's landing stays, and one brought back past it comes back")]
    public void TheReachOfTheLandingIsTheMeansOfTheSeekForward()
    {
        ViewerSeek bar = Forward(SeekMeans.Bar, 595, 681);

        ViewerSeeks within = Read([bar, new ViewerSeek(Evening.AddSeconds(5), SeekAction.Returned, SeekMeans.Key, Seconds(681), Seconds(673))], AroundThePod);
        ViewerSeeks past = Read([bar, new ViewerSeek(Evening.AddSeconds(5), SeekAction.Returned, SeekMeans.Key, Seconds(681), Seconds(672.9))], AroundThePod);

        Assert.Equal((1, 0), (within.Spans.Count, within.CameBackTo.Count));
        Assert.Equal((0, 1), (past.Spans.Count, past.CameBackTo.Count));
    }

    [Theory(DisplayName = "BR-CV-004: a seek from cut to cut labels a break at a tenth only where the shape decides every segment it passed is an advert: thirty seconds beside another advert's length are, thirty-one and a half are not, and thirty and three tenths alone are only between silences of a second")]
    [InlineData(940, 1030, 0.6, SegmentKind.Break)]
    [InlineData(940, 1031.5, 0.6, null)]
    [InlineData(700, 1030.3, 0.6, null)]
    [InlineData(700, 1030.3, 1, SegmentKind.Break)]
    public void ASeekLabelsABreakOnlyWhereTheShapeDecidesOne(double before, double second, double lasting, SegmentKind? kind)
    {
        BoundaryCandidate[] candidates =
        [
            Cut(0, BoundaryCue.RecordingEdge),
            Cut(before, BoundaryCue.Silence | BoundaryCue.SilentCut, lasting),
            Cut(1000, BoundaryCue.Silence | BoundaryCue.SilentCut, lasting),
            Cut(second, BoundaryCue.Silence | BoundaryCue.SilentCut, lasting),
            Cut(1100, BoundaryCue.Silence | BoundaryCue.SilentCut, lasting),
            Cut(1800, BoundaryCue.RecordingEdge),
        ];
        SegmentPiece[] pieces = [Piece(before, 1000), Piece(1000, second), Piece(second, 1100)];

        ViewerSeeks seeks = Read([Forward(SeekMeans.Bar, 996, second + 4)], candidates);
        IReadOnlyList<SegmentLabel?> labels = SegmentLabels.Of(pieces, Context(), [], seeks: seeks);

        SeekSpan span = Assert.Single(seeks.Spans);
        Assert.Equal((Seconds(1000), Seconds(second), kind is not null), (span.Starts, span.Ends, span.OverAdverts));
        Assert.Equal([null, kind is SegmentKind given ? Viewer(given, ViewerSeeks.MostWeight) : null, null], labels);
    }

    [Theory(DisplayName = "BR-CV-004: a seek is over adverts where every segment it passed was decided to be one, whichever rule decided it")]
    [InlineData(AdvertRule.WithoutTheLogo, AdvertRule.ShortBeside, true)]
    [InlineData(AdvertRule.HeardElsewhere, AdvertRule.CutByTheEdge, true)]
    [InlineData(AdvertRule.WithoutTheLogo, AdvertRule.None, false)]
    public void ASeekIsOverAdvertsWhicheverRuleDecidedThem(AdvertRule first, AdvertRule second, bool over)
    {
        BoundaryCandidate[] candidates = [Cut(0, BoundaryCue.RecordingEdge), Cut(1000, BoundaryCue.Silence), Cut(1037, BoundaryCue.Silence), Cut(1080, BoundaryCue.Silence), Cut(1800, BoundaryCue.RecordingEdge)];
        RecordingPieces read = new([Piece(0, 1000), Piece(1000, 1037) with { Advert = first }, Piece(1037, 1080) with { Advert = second }, Piece(1080, 1800)], [], Seconds(1800), "1:1", null) { Candidates = candidates };

        SeekSpan span = Assert.Single(ViewerSeeks.Read([Forward(SeekMeans.Bar, 997, 1082)], read).Spans);

        Assert.Equal((Seconds(1000), Seconds(1080), over), (span.Starts, span.Ends, span.OverAdverts));
    }

    [Fact(DisplayName = "BR-CV-004: what was passed takes the catalog's kind first, then a break when the shape decides every segment of it is an advert, and nothing otherwise; the catalog saying programme leaves it unused, and what the version in use found there is not read")]
    public void TheKindComesFromTheCatalogThenTheShape()
    {
        SeekSpan adverts = new(Seconds(600), Seconds(675), ViewerSeeks.MostWeight, true);
        SeekSpan plain = adverts with { OverAdverts = false };
        CatalogHeard ending = new(Seconds(590), Seconds(680), SegmentKind.Ending, 3, 1, 1, 0.8);
        CatalogHeard programme = new(Seconds(590), Seconds(680), SegmentKind.Programme, 3, 1, 1, 0.7);

        Assert.Equal(
            [SegmentKind.Ending, SegmentKind.Break, null, null],
            new SegmentKind?[]
            {
                ViewerSeeks.KindOf(adverts, [ending]),
                ViewerSeeks.KindOf(adverts, []),
                ViewerSeeks.KindOf(plain, []),
                ViewerSeeks.KindOf(adverts, [programme]),
            });
    }

    [Fact(DisplayName = "BR-CV-004: a seek labels what it passed at a tenth, the run of segments across a pod as a break, the catalog winning where it hears something, and coming back labels the programme as a returned skip does")]
    public void SeeksLabelWhatTheyPassed()
    {
        SegmentPiece[] pieces = [Piece(520, 600), Piece(600, 645), Piece(645, 660), Piece(660, 675), Piece(675, 688), Piece(688, 1800)];
        JoinedPiece pod = new(1, 3, Piece(600, 675), [SegmentKind.Break]);
        ViewerSeeks seeks = Read([Forward(SeekMeans.Bar, 595, 681)], AroundThePod);
        SegmentContext heard = Context([new CatalogHeard(Seconds(600), Seconds(645), SegmentKind.Break, 3, 2, 2, 0.6)]);

        IReadOnlyList<SegmentLabel?> labels = SegmentLabels.Of(pieces, heard, [], seeks: seeks);
        IReadOnlyList<SegmentLabel?> joined = SegmentLabels.OfJoined([pod], Context(), [], seeks);

        Assert.Equal(
            [null, new SegmentLabel(SegmentKind.Break, 0.6, SegmentLabelSource.Catalog), Viewer(SegmentKind.Break, 0.1), Viewer(SegmentKind.Break, 0.1), null, null],
            labels);
        Assert.Equal([Viewer(SegmentKind.Break, 0.1)], joined);
    }

    [Fact(DisplayName = "BR-CV-004: coming back into what a seek passed labels ten seconds from there as the programme at two tenths")]
    public void ComingBackLabelsTheProgramme()
    {
        SegmentPiece[] pieces = [Piece(520, 600), Piece(600, 612), Piece(612, 675), Piece(675, 1800)];
        ViewerSeeks seeks = Read(
            [Forward(SeekMeans.Bar, 595, 681), new ViewerSeek(Evening.AddSeconds(20), SeekAction.Returned, SeekMeans.Bar, Seconds(690), Seconds(601))],
            AroundThePod);

        IReadOnlyList<SegmentLabel?> labels = SegmentLabels.Of(pieces, Context(), [], seeks: seeks);

        Assert.Equal([null, Viewer(SegmentKind.Programme, 0.2), null, null], labels);
    }

    private static ViewerSeeks Read(ViewerSeek[] seeks, BoundaryCandidate[] candidates) => ViewerSeeks.Read(seeks, Decided(candidates));

    private static RecordingPieces Decided(BoundaryCandidate[] candidates)
    {
        BoundaryCandidate[] ordered = [.. candidates.OrderBy(candidate => candidate.At)];
        AdvertsByLength adverts = AdvertsByLength.Of(ordered, [], (_, _) => false);
        SegmentPiece[] pieces = [.. ordered.Zip(ordered.Skip(1)).Select((pair, at) => Piece(pair.First.At.TotalSeconds, pair.Second.At.TotalSeconds) with { Advert = adverts.RuleOf(at) })];

        return new RecordingPieces(pieces, [], ordered[^1].At, "1:1", "架空の物語") { Candidates = ordered };
    }

    private static ViewerSeek Forward(SeekMeans means, double from, double to) => new(Evening, SeekAction.Forward, means, Seconds(from), Seconds(to));

    private static BoundaryCandidate Cut(double at, BoundaryCue cues, double lasting = 1)
        => cues.HasFlag(BoundaryCue.SilentCut)
            ? new(Seconds(at), Seconds(at), Seconds(at), cues | BoundaryCue.AdvertCut, 70, Seconds(lasting)) { Cut = new AdvertCut(Seconds(at), Seconds(lasting)) }
            : new(Seconds(at), Seconds(at), Seconds(at), cues, 0, TimeSpan.Zero);

    private static SegmentLabel Viewer(SegmentKind kind, double weight) => new(kind, weight, SegmentLabelSource.Viewer);

    private static SegmentPiece Piece(double from, double to)
        => new(Seconds(from), Seconds(to), Seconds(to - from), SegmentFeatureValues.Of(new Dictionary<string, double?> { [SegmentFeature.OutsideGuide] = 0 }));

    private static SegmentContext Context(IReadOnlyList<CatalogHeard>? catalog = null)
        => new(new NetworkId(1), new ServiceId(1), "架空の物語", null, null, [], catalog ?? [], []);

    private static TimeSpan Seconds(double seconds) => TimeSpan.FromSeconds(seconds);
}
