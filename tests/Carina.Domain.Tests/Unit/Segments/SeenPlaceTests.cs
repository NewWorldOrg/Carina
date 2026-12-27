using Carina.Domain.Segments;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class SeenPlaceTests
{
    [Theory(DisplayName = "BR-CD-037: a place looked at is the place to see when both its ends lie within a tenth of a second")]
    [InlineData(600, 615, true)]
    [InlineData(600.1, 614.9, true)]
    [InlineData(600.11, 615, false)]
    [InlineData(600, 614.89, false)]
    public void APlaceSeenIsKnownAgain(double starts, double ends, bool same)
        => Assert.Equal(same, new SeenPlace(Seconds(600), Seconds(615), true).Is(new PlaceToSee(Seconds(starts), Seconds(ends))));

    [Fact(DisplayName = "a place looked at lies inside the recording and ends after it starts")]
    public void APlaceRunsForward()
    {
        Assert.Throws<ArgumentException>(() => new SeenPlace(Seconds(15), Seconds(15), false));
        Assert.Throws<ArgumentOutOfRangeException>(() => new SeenPlace(Seconds(-1), Seconds(15), false));
    }

    private static TimeSpan Seconds(double seconds) => TimeSpan.FromSeconds(seconds);
}
