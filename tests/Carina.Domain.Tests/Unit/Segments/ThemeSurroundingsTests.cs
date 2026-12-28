using Carina.Domain.Segments;

using static Carina.Domain.Tests.Unit.Segments.ThemeScenes;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class ThemeSurroundingsTests
{
    [Theory(DisplayName = "BR-CD-038: a place reaches into what the programme announces when more than a second of it lies there, and not while it ends in the silence that starts there")]
    [InlineData(1660, 1701.2, false)]
    [InlineData(1660, 1701.5, true)]
    [InlineData(1714, 1750, false)]
    [InlineData(1713.95, 1750, true)]
    [InlineData(1690, 1730, true)]
    public void APlaceReachesIntoAnAnnouncement(double starts, double ends, bool reaches)
    {
        ThemeSurroundings around = Around(Readings.QuietAround(1700, 2.6).QuietAround(1715, 1.4));

        Assert.Equal([(1700, 1715)], around.Announcements.Select(stretch => (stretch.Starts.TotalSeconds, stretch.Ends.TotalSeconds)));
        Assert.Equal((reaches, false), (around.ReachesIntoAnnouncements(Place(starts, ends)), around.ReachesIntoAdverts(Place(starts, ends))));
    }

    [Theory(DisplayName = "BR-CD-022, BR-CD-038: a place reaches into adverts when more than a second of it lies there")]
    [InlineData(560, 601, false)]
    [InlineData(560, 601.05, true)]
    [InlineData(629, 700, false)]
    [InlineData(628.95, 700, true)]
    public void APlaceReachesIntoAdverts(double starts, double ends, bool reaches)
    {
        ThemeSurroundings around = Around(Readings.Silent(600, 615, 630));

        Assert.Equal((false, reaches), (around.ReachesIntoAnnouncements(Place(starts, ends)), around.ReachesIntoAdverts(Place(starts, ends))));
    }

    private static ThemeSurroundings Around(SyntheticReadings readings) => Surroundings(readings.Evidence(), CaptionScenes.Documentary());

    private static ThemePlace Place(double starts, double ends) => new(SegmentKind.Ending, TimeSpan.FromSeconds(starts), TimeSpan.FromSeconds(ends));
}
