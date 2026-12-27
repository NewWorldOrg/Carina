using Carina.Domain.Segments;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class GreyPictureTests
{
    private static readonly GreyPicture Picture = new(4, 2, new byte[] { 0, 10, 20, 30, 40, 50, 60, 70 });

    [Fact(DisplayName = "an area of a picture is averaged by how much of each point it covers")]
    public void AnAreaIsAveraged()
    {
        Assert.Equal([25f], Picture.Area(0, 0, 2, 1));
        Assert.Equal([0f, 10, 40, 50], Picture.Area(0, 0, 2, 2));
        Assert.Equal([30f], Picture.Area(0.5, 0, 2, 1));
        Assert.Equal([0f, 0, 10, 0, 0, 10, 40, 40, 50], Picture.Area(0, 0, 1.5, 3).Select(light => MathF.Round(light, 3)));
    }

    [Fact(DisplayName = "what lies outside a picture is black")]
    public void OutsideIsBlack()
    {
        Assert.Equal([0f, 0, 0, 0], Picture.Area(-1, -1, 2, 2));
        Assert.Equal([70f, 0, 0, 0], Picture.Area(3, 1, 2, 2));
        Assert.Equal([0f], Picture.Area(10, 10, 2, 1));
    }

    [Fact(DisplayName = "a picture holds one light for each of its points")]
    public void APictureHoldsALightForEachPoint()
    {
        Assert.Throws<ArgumentException>(() => new GreyPicture(4, 2, new byte[7]));
        Assert.Throws<ArgumentOutOfRangeException>(() => new GreyPicture(0, 2, Array.Empty<byte>()));
        Assert.Throws<ArgumentOutOfRangeException>(() => Picture.Area(0, 0, 0, 1));
    }
}
