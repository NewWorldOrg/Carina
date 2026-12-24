using Carina.Domain.Segments;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class ProgrammeSpanTests
{
    [Theory(DisplayName = "BR-CD-022: a film shown in other episodes may open a programme within its first third, which counts for at least six minutes and at most twenty, and leaves out the last fifteen seconds of a shorter programme")]
    [InlineData(5, 4.75)]
    [InlineData(6, 5.75)]
    [InlineData(6.5, 6)]
    [InlineData(15, 6)]
    [InlineData(18, 6)]
    [InlineData(24, 8)]
    [InlineData(30, 10)]
    [InlineData(54, 18)]
    [InlineData(60, 20)]
    [InlineData(120, 20)]
    public void AFilmLiesInTheFirstOrTheLastThird(double lasting, double within)
    {
        ProgrammeSpan programme = new(TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1 + lasting));

        Assert.Equal(TimeSpan.FromMinutes(within), programme.FilmsWithin);
        Assert.Equal((TimeSpan.FromSeconds(45), TimeSpan.FromMinutes(1 + within + 3)), programme.PartFor(SegmentKind.Opening, TimeSpan.FromMinutes(3)));
        Assert.Equal((TimeSpan.FromMinutes(1 + lasting - within - 3), TimeSpan.FromSeconds((60 * (1 + lasting)) + 15)), programme.PartFor(SegmentKind.Ending, TimeSpan.FromMinutes(3)));
    }

    [Theory(DisplayName = "BR-CD-021: a place nearer the programme's start is an opening when it starts near that start, and one nearer its end an ending when it ends near that end")]
    [InlineData(45, 100, SegmentKind.Opening)]
    [InlineData(44, 100, null)]
    [InlineData(420, 500, SegmentKind.Opening)]
    [InlineData(421, 500, null)]
    [InlineData(1400, 1500, SegmentKind.Ending)]
    [InlineData(1399, 1499, null)]
    [InlineData(1800, 1875, SegmentKind.Ending)]
    [InlineData(1800, 1876, null)]
    public void WhatAPlaceMayBeIsToldByTheEdgeItIsNear(double starts, double ends, SegmentKind? kind)
        => Assert.Equal(kind, new ProgrammeSpan(TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(1860)).ThemeAt(TimeSpan.FromSeconds(starts), TimeSpan.FromSeconds(ends), TimeSpan.FromMinutes(6)));
}
