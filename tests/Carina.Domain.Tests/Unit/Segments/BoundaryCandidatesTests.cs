using Carina.Domain.Segments;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class BoundaryCandidatesTests
{
    private const double Length = 600;

    private static readonly SegmentContext Bare = Context();

    [Fact(DisplayName = "BR-CD-023: sound quieter than -55 dBFS for 0.15 seconds or more is a silence at its middle; shorter, or at -55 dBFS, is not")]
    public void QuietLongEnoughIsASilence()
    {
        IReadOnlyList<BoundaryCandidate> found = Inner(new SyntheticReadings(Length)
            .Quiet(100, 100.16, 111)
            .Quiet(200, 200.14, 111)
            .Quiet(300, 300.5, 110));

        BoundaryCandidate silence = Assert.Single(found);

        Assert.Equal((BoundaryCue.Silence, TimeSpan.FromSeconds(100.08)), (silence.Cues, silence.At));
    }

    [Fact(DisplayName = "frames darker than a tenth of full scale for 0.15 seconds or more are black; brighter or briefer are not")]
    public void DarkLongEnoughIsBlack()
    {
        IReadOnlyList<BoundaryCandidate> found = Inner(new SyntheticReadings(Length)
            .Black(100, 100.2, 25)
            .Black(200, 200.4, 26)
            .Black(300, 300, 0));

        BoundaryCandidate black = Assert.Single(found);
        Assert.Equal(BoundaryCue.Black, black.Cues);
        Assert.Equal(TimeSpan.FromSeconds(100.15), black.At);
    }

    [Fact(DisplayName = "a change of scene is no candidate of its own, and corroborates a silence when the frame moved the threshold's share of full scale or more")]
    public void AChangeOfSceneOnlyCorroboratesASilence()
    {
        SyntheticReadings readings = new SyntheticReadings(Length)
            .Cut(50, 0.9)
            .QuietAround(100, level: SyntheticReadings.Pause).Cut(100, 0.3)
            .QuietAround(200, level: SyntheticReadings.Pause).Cut(200, 0.29)
            .QuietAround(300, level: SyntheticReadings.Pause).Cut(300, 0.2);

        Assert.Equal([true, false, false], [.. Inner(readings).Select(IsSilentCut)]);
        Assert.Equal([TimeSpan.FromSeconds(100), TimeSpan.FromSeconds(200), TimeSpan.FromSeconds(300)], [.. Inner(readings).Select(candidate => candidate.At)]);
    }

    [Fact(DisplayName = "a silence with a change of scene within half a second of its middle, or black over it, is a silent cut")]
    public void ACorroboratedSilenceIsASilentCut()
    {
        IReadOnlyList<BoundaryCandidate> found = Inner(new SyntheticReadings(Length)
            .QuietAround(100, level: SyntheticReadings.Pause).Cut(100.4, 0.9)
            .QuietAround(200, level: SyntheticReadings.Pause).Black(199.8, 200.2)
            .QuietAround(300, level: SyntheticReadings.Pause).Cut(300.8, 0.9));

        Assert.True(IsSilentCut(found[0]));
        Assert.True(IsSilentCut(found[1]));
        Assert.False(IsSilentCut(found[2]));
        Assert.Equal(BoundaryCue.Silence | BoundaryCue.SilentCut, found[0].Cues);
        Assert.Equal(BoundaryCue.Silence | BoundaryCue.SilentCut | BoundaryCue.Black, found[1].Cues);
        Assert.Equal(BoundaryCue.Silence, found[2].Cues);
        Assert.Equal(TimeSpan.FromSeconds(300), found[2].At);
    }

    [Fact(DisplayName = "a silence as quiet on average as -90 dBFS, the silence an edit leaves, is a silent cut whatever the picture does, and a pause louder than that is not")]
    public void ASilenceAsQuietAsAnEditIsASilentCut()
    {
        IReadOnlyList<BoundaryCandidate> found = Inner(new SyntheticReadings(Length)
            .QuietAround(100)
            .QuietAround(200, level: 180)
            .QuietAround(300, level: 179)
            .QuietAround(400, level: SyntheticReadings.Pause));

        Assert.Equal([100d, 200, 300, 400], [.. found.Select(candidate => candidate.At.TotalSeconds)]);
        Assert.Equal([true, true, false, false], [.. found.Select(IsSilentCut)]);
    }

    [Fact(DisplayName = "BR-CD-007: a stretch of digital silence of 0.4 seconds or more is a cut between adverts at its middle that carries its own length, and a shorter one, or a silence one step above digital however long, is none")]
    public void DigitalSilenceLongEnoughIsACutBetweenAdverts()
    {
        IReadOnlyList<BoundaryCandidate> found = Inner(new SyntheticReadings(Length)
            .Quiet(100, 100.4)
            .Quiet(200, 200.38)
            .Quiet(300, 301, 254));

        Assert.Equal([100.2, 200.19, 300.5], [.. found.Select(candidate => candidate.At.TotalSeconds)]);
        Assert.Equal(new AdvertCut(TimeSpan.FromSeconds(100.2), TimeSpan.FromSeconds(0.4)), found[0].Cut);
        Assert.Null(found[1].Cut);
        Assert.Null(found[2].Cut);
        Assert.Equal([true, false, false], [.. found.Select(candidate => candidate.Cues.HasFlag(BoundaryCue.AdvertCut))]);
        Assert.Equal([true, true, true], [.. found.Select(IsSilentCut)]);
    }

    [Fact(DisplayName = "BR-CD-007: a cut between adverts stands in the middle of its own digital silence with that silence's length, whatever it took in: a shallower silence before it, a longer quiet around it, or the pause after it")]
    public void ACutStandsInTheMiddleOfItsOwnSilence()
    {
        IReadOnlyList<BoundaryCandidate> found = Inner(new SyntheticReadings(Length)
            .Quiet(131.1, 131.62, SyntheticReadings.Pause).Cut(131.4, 0.9).Quiet(132.4, 132.96)
            .Quiet(300, 302, SyntheticReadings.Pause).Quiet(301.2, 301.8)
            .Quiet(400, 401).Quiet(401.5, 402.5, SyntheticReadings.Pause));

        Assert.Equal([132.68, 301.5, 400.5], [.. found.Select(candidate => candidate.At.TotalSeconds)]);
        Assert.Equal([0.56, 0.6, 1], [.. found.Select(candidate => Math.Round(candidate.Cut!.Length.TotalSeconds, 9))]);
        Assert.Equal([132.68, 301.5, 400.5], [.. found.Select(candidate => candidate.Cut!.At.TotalSeconds)]);
    }

    [Fact(DisplayName = "BR-CD-007: a silence any part of which stands for sound that never came says so, and one beside it that was broadcast does not")]
    public void ASilenceThatStandsForLostSoundSaysSo()
    {
        IReadOnlyList<BoundaryCandidate> found = Inner(new SyntheticReadings(Length)
            .Lost(100, 101)
            .Quiet(200, 200.6).Lost(200.6, 200.8)
            .Quiet(300, 300.6).Lost(303, 303.2));

        Assert.Equal([(100.5, (bool?)true), (200.4, true), (300.3, false), (303.1, null)], [.. found.Select(candidate => (candidate.At.TotalSeconds, candidate.Cut?.StandsForLostSound))]);
    }

    [Fact(DisplayName = "BR-CD-007: two cuts between adverts within two seconds of each other are not merged, and each keeps its own middle and length")]
    public void CutsNearEachOtherAreNotMerged()
    {
        IReadOnlyList<BoundaryCandidate> found = Inner(new SyntheticReadings(Length).Quiet(400, 401).Quiet(401.4, 401.9).Quiet(403, 403.44));

        Assert.Equal(
            [(400.5, 1d), (401.65, 0.5), (403.22, 0.44)],
            [.. found.Select(candidate => (candidate.Cut!.At.TotalSeconds, Math.Round(candidate.Cut.Length.TotalSeconds, 9)))]);
        Assert.Equal([400.5, 401.65, 403.22], [.. found.Select(candidate => candidate.At.TotalSeconds)]);
    }

    [Fact(DisplayName = "the channels turning from alike to unlike, and captions and what is drawn in the corners coming and going, are no candidates")]
    public void ChannelsCaptionsAndCornersAreNoCandidates()
        => Assert.Empty(Inner(new SyntheticReadings(Length)
            .Channels(250, Length, 100)
            .Captioned(second => second is (>= 50 and < 90) or (>= 300 and < 400))
            .Corners(SyntheticCorners.Drawn((int)Length, SyntheticCorners.TopRight, second => second is < 200 or >= 260, 1))));

    [Fact(DisplayName = "the edges of what the catalog heard as a kind it counts as and the programme's start and end by the guide are candidates, and the edges of a stretch of a kind it cannot tell are not")]
    public void CatalogAndGuideEdgesAreCandidates()
    {
        SegmentContext context = Context(
            starts: TimeSpan.FromSeconds(30),
            ends: TimeSpan.FromSeconds(570),
            catalog:
            [
                new CatalogHeard(TimeSpan.FromSeconds(200), TimeSpan.FromSeconds(215), SegmentKind.Break),
                new CatalogHeard(TimeSpan.FromSeconds(300), TimeSpan.FromSeconds(327), null),
            ]);

        IReadOnlyList<BoundaryCandidate> found = BoundaryCandidates.Find(new SyntheticReadings(Length).Evidence(), context);

        Assert.Equal(
            [(30d, BoundaryCue.GuideEdge), (200d, BoundaryCue.CatalogEdge), (215d, BoundaryCue.CatalogEdge), (570d, BoundaryCue.GuideEdge)],
            [.. found.Skip(1).SkipLast(1).Select(candidate => (candidate.At.TotalSeconds, candidate.Cues))]);
    }

    [Fact(DisplayName = "candidates within two seconds are merged into the stronger, which keeps its second and gathers every cue")]
    public void CandidatesWithinTwoSecondsMergeIntoTheStronger()
    {
        IReadOnlyList<BoundaryCandidate> found = Inner(new SyntheticReadings(Length)
            .Black(98.4, 98.6).QuietAround(100).Cut(100, 0.9).QuietAround(101.9, level: SyntheticReadings.Pause)
            .QuietAround(200).QuietAround(202.5));

        Assert.Equal([TimeSpan.FromSeconds(100), TimeSpan.FromSeconds(200), TimeSpan.FromSeconds(202.5)], [.. found.Select(candidate => candidate.At)]);
        Assert.Equal(BoundaryCue.Black | BoundaryCue.Silence | BoundaryCue.SilentCut | BoundaryCue.AdvertCut, found[0].Cues);
    }

    [Fact(DisplayName = "an edge of what the catalog heard is taken in by a cut within two seconds of it, and stands on its own otherwise")]
    public void ACatalogEdgeIsTakenInByACut()
    {
        SegmentContext context = Context(catalog: [new CatalogHeard(TimeSpan.FromSeconds(301.2), TimeSpan.FromSeconds(316.2), SegmentKind.Break)]);

        IReadOnlyList<BoundaryCandidate> found = BoundaryCandidates.Find(new SyntheticReadings(Length).QuietAround(300).Cut(300, 0.9).Evidence(), context);

        Assert.Equal(
            [(300d, BoundaryCue.Silence | BoundaryCue.SilentCut | BoundaryCue.AdvertCut | BoundaryCue.CatalogEdge), (316.2, BoundaryCue.CatalogEdge)],
            [.. found.Skip(1).SkipLast(1).Select(candidate => (candidate.At.TotalSeconds, candidate.Cues))]);
    }

    [Fact(DisplayName = "the recording's own ends are candidates that take in what lies within two seconds of them, and nothing past the end is one")]
    public void TheEndsTakeInWhatIsNearThem()
    {
        IReadOnlyList<BoundaryCandidate> found = BoundaryCandidates.Find(
            new SyntheticReadings(Length, Length + 10).QuietAround(1.5).Cut(1.5, 0.9).QuietAround(598.5, level: SyntheticReadings.Pause).QuietAround(605).Evidence(),
            Bare);

        Assert.Equal(2, found.Count);
        Assert.Equal(TimeSpan.Zero, found[0].At);
        Assert.Equal(BoundaryCue.RecordingEdge | BoundaryCue.Silence | BoundaryCue.SilentCut | BoundaryCue.AdvertCut, found[0].Cues);
        Assert.Equal(new AdvertCut(TimeSpan.FromSeconds(1.5), TimeSpan.FromSeconds(0.52)), found[0].Cut);
        Assert.Equal(TimeSpan.FromSeconds(Length), found[1].At);
        Assert.Equal(BoundaryCue.RecordingEdge | BoundaryCue.Silence, found[1].Cues);
    }

    [Fact(DisplayName = "the snaps are the seconds of the merged candidates, without the recording's own ends")]
    public void TheSnapsAreTheMergedSeconds()
    {
        IReadOnlyList<BoundaryCandidate> found = BoundaryCandidates.Find(
            new SyntheticReadings(Length).QuietAround(1).QuietAround(100).QuietAround(101, level: SyntheticReadings.Pause).QuietAround(250).Evidence(),
            Bare);

        Assert.Equal([TimeSpan.FromSeconds(100), TimeSpan.FromSeconds(250)], BoundaryCandidates.Snaps(found));
    }

    private static IReadOnlyList<BoundaryCandidate> Inner(SyntheticReadings readings)
    {
        IReadOnlyList<BoundaryCandidate> found = BoundaryCandidates.Find(readings.Evidence(), Bare);

        Assert.True(found[0].IsRecordingEdge);
        Assert.True(found[^1].IsRecordingEdge);

        return [.. found.Skip(1).SkipLast(1)];
    }

    private static bool IsSilentCut(BoundaryCandidate candidate) => candidate.Cues.HasFlag(BoundaryCue.SilentCut);

    private static SegmentContext Context(TimeSpan? starts = null, TimeSpan? ends = null, IReadOnlyList<CatalogHeard>? catalog = null)
        => new(starts, ends, [], catalog ?? []);
}
