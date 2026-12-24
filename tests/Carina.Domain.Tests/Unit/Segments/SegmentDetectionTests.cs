using Carina.Domain.Segments;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class SegmentDetectionTests
{
    private static readonly TimeSpan HalfAnHour = TimeSpan.FromMinutes(30);

    [Fact(DisplayName = "a sequence with breaks is marked, with the share of the length the breaks take")]
    public void ASequenceWithBreaksIsMarked()
    {
        SegmentDetection detection = SegmentDetection.Judged(Tiled(300, 60, 1440), HalfAnHour, []);

        Assert.Equal(SegmentDetectionState.Marked, detection.State);
        Assert.Equal(60d / 1800, detection.CmShare, 12);
        Assert.Equal(3, detection.Segments.Count);
    }

    [Fact(DisplayName = "a sequence of programme alone is nothing found, with no share taken by breaks")]
    public void ProgrammeAloneIsNothingFound()
    {
        SegmentDetection detection = SegmentDetection.Judged(Tiled(1800), HalfAnHour, []);

        Assert.Equal(SegmentDetectionState.NothingFound, detection.State);
        Assert.Equal(0, detection.CmShare);
        Assert.Equal(SegmentKind.Programme, Assert.Single(detection.Segments).Kind);
    }

    [Fact(DisplayName = "breaks taking more than half the length are discarded, keeping the sequence and the share")]
    public void MoreThanHalfIsDiscarded()
    {
        SegmentDetection detection = SegmentDetection.Judged(Tiled(899.99, 900.01), HalfAnHour, []);

        Assert.Equal(SegmentDetectionState.Discarded, detection.State);
        Assert.Equal(900.01 / 1800, detection.CmShare, 12);
        Assert.Equal(2, detection.Segments.Count);
    }

    [Fact(DisplayName = "breaks taking exactly half the length are not discarded")]
    public void ExactlyHalfIsKept()
    {
        SegmentDetection detection = SegmentDetection.Judged(Tiled(900, 900), HalfAnHour, []);

        Assert.Equal(SegmentDetectionState.Marked, detection.State);
        Assert.Equal(0.5, detection.CmShare);
    }

    [Fact(DisplayName = "BR-CD-016: what the recording holds before its programme starts counts for nothing in the share the breaks take, so it discards no detection")]
    public void WhatIsBeforeTheProgrammeIsNotCounted()
    {
        SegmentSpan[] segments = [Span(0, 1000, SegmentKind.Break), Span(1000, 1400, SegmentKind.Programme), Span(1400, 1800, SegmentKind.Break)];
        SegmentDetection whole = SegmentDetection.Judged(segments, HalfAnHour, []);
        SegmentDetection half = SegmentDetection.Judged(segments, HalfAnHour, [], TimeSpan.FromSeconds(1000));
        SegmentDetection more = SegmentDetection.Judged(segments, HalfAnHour, [], TimeSpan.FromSeconds(999.98));

        Assert.Equal((SegmentDetectionState.Discarded, 1400d / 1800, null), (whole.State, whole.CmShare, whole.ProgrammeFrom));
        Assert.Equal((SegmentDetectionState.Marked, 0.5, TimeSpan.FromSeconds(1000)), (half.State, half.CmShare, half.ProgrammeFrom));
        Assert.Equal((SegmentDetectionState.Discarded, 400.02 / 800.02), (more.State, more.CmShare));
        Assert.Equal(segments, half.Segments);
    }

    [Fact(DisplayName = "BR-CD-016: where the programme starts is kept to the hundredth of a second its stretches are kept to")]
    public void WhereTheProgrammeStartsIsKeptToTheHundredth()
    {
        SegmentDetection detection = SegmentDetection.Judged(
            [Span(0, 12.35, SegmentKind.Break), Span(12.35, 1800, SegmentKind.Programme)],
            HalfAnHour,
            [],
            TimeSpan.FromSeconds(12.3467));

        Assert.Equal((TimeSpan.FromSeconds(12.35), 0d), (detection.ProgrammeFrom, detection.CmShare));
    }

    [Fact(DisplayName = "a programme starts inside its recording")]
    public void AProgrammeStartsInsideItsRecording()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => SegmentDetection.Judged(Tiled(1800), HalfAnHour, [], TimeSpan.Zero));
        Assert.Throws<ArgumentOutOfRangeException>(() => SegmentDetection.Judged(Tiled(1800), HalfAnHour, [], HalfAnHour));
    }

    [Fact(DisplayName = "more than 80 stretches an hour are discarded, and 80 an hour are kept")]
    public void MoreThanEightyStretchesAnHourAreDiscarded()
    {
        SegmentDetection forty = SegmentDetection.Judged(Tiled([.. Enumerable.Repeat(45.0, 40)]), HalfAnHour, []);
        SegmentDetection fortyOne = SegmentDetection.Judged(Tiled([.. Enumerable.Repeat(45.0, 39), 22.5, 22.5]), HalfAnHour, []);
        SegmentDetection anHour = SegmentDetection.Judged(Tiled([.. Enumerable.Repeat(45.0, 80)]), TimeSpan.FromHours(1), []);

        Assert.Equal(SegmentDetectionState.Marked, forty.State);
        Assert.Equal(SegmentDetectionState.Discarded, fortyOne.State);
        Assert.Equal(SegmentDetectionState.Marked, anHour.State);
        Assert.Equal(41, fortyOne.Segments.Count);
    }

    [Fact(DisplayName = "BR-CD-007: an opening and an ending count as the programme they lie in, so finding them in a recording of five minutes takes none of its adverts away")]
    public void OpeningsAndEndingsCountAsTheProgramme()
    {
        TimeSpan fiveMinutes = TimeSpan.FromSeconds(300);
        SegmentSpan[] segments =
        [
            Span(0, 6, SegmentKind.Break), Span(6, 20, SegmentKind.Programme), Span(20, 80, SegmentKind.Opening), Span(80, 130, SegmentKind.Programme),
            Span(130, 160, SegmentKind.Break), Span(160, 210, SegmentKind.Ending), Span(210, 285, SegmentKind.Programme), Span(285, 300, SegmentKind.Break),
        ];
        SegmentDetection detection = SegmentDetection.Judged(segments, fiveMinutes, []);

        Assert.Equal(SegmentDetectionState.Marked, detection.State);
        Assert.Equal(segments, detection.Segments);
        Assert.Equal(SegmentDetectionState.Discarded, SegmentDetection.Judged(Tiled([.. Enumerable.Repeat(37.5, 8)]), fiveMinutes, []).State);
    }

    [Fact(DisplayName = "the snaps are kept to a hundredth of a second")]
    public void TheSnapsAreKeptToAHundredth()
        => Assert.Equal(
            [TimeSpan.FromSeconds(300.01), TimeSpan.FromSeconds(912.28)],
            SegmentDetection.Judged(Tiled(1800), HalfAnHour, [TimeSpan.FromSeconds(300.006), TimeSpan.FromSeconds(912.2812)]).Snaps);

    [Fact(DisplayName = "a sequence that leaves a gap, overlaps, misses either end or puts two stretches of one kind side by side is refused")]
    public void ABrokenSequenceIsRefused()
    {
        Assert.Throws<ArgumentException>(() => SegmentDetection.Judged([], HalfAnHour, []));
        Assert.Throws<ArgumentException>(() => SegmentDetection.Judged(
            [Span(0, 300, SegmentKind.Programme), Span(310, 1800, SegmentKind.Break)],
            HalfAnHour,
            []));
        Assert.Throws<ArgumentException>(() => SegmentDetection.Judged([Span(1, 1800, SegmentKind.Programme)], HalfAnHour, []));
        Assert.Throws<ArgumentException>(() => SegmentDetection.Judged([Span(0, 1700, SegmentKind.Programme)], HalfAnHour, []));
        Assert.Throws<ArgumentException>(() => SegmentDetection.Judged(
            [Span(0, 300, SegmentKind.Programme), Span(300, 1800, SegmentKind.Programme)],
            HalfAnHour,
            []));
    }

    private static SegmentSpan[] Tiled(params double[] lengths)
    {
        List<SegmentSpan> spans = [];
        TimeSpan reached = TimeSpan.Zero;

        foreach (double length in lengths)
        {
            TimeSpan ends = reached + TimeSpan.FromSeconds(length);

            spans.Add(new SegmentSpan(reached, ends, spans.Count % 2 is 0 ? SegmentKind.Programme : SegmentKind.Break, 0.9));
            reached = ends;
        }

        return [.. spans];
    }

    private static SegmentSpan Span(double starts, double ends, SegmentKind kind)
        => new(TimeSpan.FromSeconds(starts), TimeSpan.FromSeconds(ends), kind, 0.9);
}
