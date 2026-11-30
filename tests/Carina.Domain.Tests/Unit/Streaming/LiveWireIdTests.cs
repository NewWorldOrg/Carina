using Carina.Domain.Streaming;

namespace Carina.Domain.Tests.Unit.Streaming;

[Trait("Category", "Unit")]
public sealed class LiveWireIdTests
{
    private const string Said = "0123456789abcdef0123456789abcdef";

    [Fact]
    public void ThirtyTwoLowerCaseHexadecimalDigitsAreAWireId()
    {
        Assert.Equal(Said, LiveWireId.Read(Said)?.Value);
    }

    [Theory]
    [InlineData("")]
    [InlineData("0123456789abcdef0123456789abcde")]
    [InlineData("0123456789abcdef0123456789abcdef0")]
    [InlineData("0123456789ABCDEF0123456789ABCDEF")]
    [InlineData("0123456789abcdef0123456789abcdeg")]
    [InlineData("01234567-89ab-cdef-0123-456789abcdef")]
    [InlineData(" 0123456789abcdef0123456789abcde")]
    public void AnythingElseIsNoWireId(string said)
    {
        Assert.Null(LiveWireId.Read(said));
    }

    [Fact]
    public void NothingSaidIsNoWireId()
    {
        Assert.Null(LiveWireId.Read(null));
    }

    [Fact]
    public void AWireIdOfAnyOtherShapeCannotBeMade()
    {
        Assert.Throws<ArgumentException>(() => new LiveWireId("0123456789ABCDEF0123456789ABCDEF"));
    }

    [Fact]
    public void TwoWireIdsSayingTheSameDigitsAreTheSame()
    {
        Assert.Equal(new LiveWireId(Said), LiveWireId.Read(Said));
    }
}
