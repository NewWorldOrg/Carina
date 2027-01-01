using Carina.Domain.Recordings;

namespace Carina.Domain.Tests.Unit.Recordings;

[Trait("Category", "Unit")]
public sealed class ReservedDiskNamesTests
{
    private static readonly ReservedDiskNames Reserved = new(
        [new OutputRoot("primary"), new OutputRoot("bulk")],
        [new OutputRoot("encoded"), new OutputRoot("thumbnails"), new OutputRoot("captions")]);

    [Theory(DisplayName = "a name this process records to, or uses for another place, is held")]
    [InlineData("primary")]
    [InlineData("bulk")]
    [InlineData("encoded")]
    [InlineData("thumbnails")]
    [InlineData("captions")]
    public void ANameThisProcessUsesIsHeld(string name)
    {
        Assert.True(Reserved.Holds(new OutputRoot(name)));
        Assert.True(Reserved.Holds(name));
    }

    [Theory(DisplayName = "a name that differs from one this process uses only by the case of its letters is held too")]
    [InlineData("Primary")]
    [InlineData("THUMBNAILS")]
    [InlineData("Encoded")]
    public void ANameDifferingOnlyByCaseIsHeld(string name)
    {
        Assert.True(Reserved.Holds(new OutputRoot(name)));
        Assert.True(Reserved.Holds(name));
    }

    [Theory(DisplayName = "a name nothing in this process uses is free, and so is no name at all")]
    [InlineData("shelf-a-0a1b2c3d")]
    [InlineData("thumbnails-2")]
    [InlineData(null)]
    public void ANameNothingUsesIsFree(string? name)
    {
        Assert.False(Reserved.Holds(name));
        Assert.False(ReservedDiskNames.None.Holds("primary"));
    }

    [Theory(DisplayName = "a row is set aside when its name belongs to another place, or differs from a root recorded to only by case")]
    [InlineData("encoded")]
    [InlineData("thumbnails")]
    [InlineData("Captions")]
    [InlineData("Primary")]
    public void ARowUnderAnotherPlacesNameIsSetAside(string name)
        => Assert.True(Reserved.SetsAside(new OutputRoot(name)));

    [Theory(DisplayName = "the row of a root this process records to is its own and is not set aside, nor is the row of a free name")]
    [InlineData("primary")]
    [InlineData("bulk")]
    [InlineData("shelf-a-0a1b2c3d")]
    public void TheRowOfARootRecordedToIsNotSetAside(string name)
        => Assert.False(Reserved.SetsAside(new OutputRoot(name)));

    [Fact]
    public void TheNamesAreAskedForSomethingRatherThanNothing()
    {
        Assert.Throws<ArgumentNullException>(() => new ReservedDiskNames(null!, []));
        Assert.Throws<ArgumentNullException>(() => new ReservedDiskNames([], null!));
        Assert.Throws<ArgumentNullException>(() => Reserved.Holds((OutputRoot)null!));
    }
}
