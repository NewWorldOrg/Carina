using Carina.Domain.Channels;

namespace Carina.Domain.Tests.Unit.Channels;

[Trait("Category", "Unit")]
public sealed class NetworkIdTests
{
    [Theory]
    [InlineData(-1)]
    [InlineData(65536)]
    public void ANetworkIdOutsideSixteenBitsIsRefused(int value)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new NetworkId(value));
    }

    [Theory]
    [InlineData(4, true)]
    [InlineData(6, true)]
    [InlineData(7, true)]
    [InlineData(5, false)]
    [InlineData(32736, false)]
    public void ASatelliteHasANetworkOfItsOwnNumber(int value, bool satellite)
    {
        Assert.Equal(satellite, new NetworkId(value).IsOfASatellite);
    }

    [Fact]
    public void TheSameNumberIsTheSameIdentifier()
    {
        Assert.Equal(new NetworkId(4), new NetworkId(4));
        Assert.Equal(new NetworkId(4).GetHashCode(), new NetworkId(4).GetHashCode());
    }
}
