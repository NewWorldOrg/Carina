using Carina.Domain.Recordings;

namespace Carina.Domain.Tests.Unit.Recordings;

[Trait("Category", "Unit")]
public sealed class DiskFolderTests
{
    [Theory]
    [InlineData("shelf-a")]
    [InlineData("棚 その1")]
    [InlineData("back\\slash")]
    [InlineData("...")]
    public void AFolderIsWhateverOneEntryOfADirectoryCanBeCalled(string name)
    {
        Assert.True(DiskFolder.IsUsable(name));
        Assert.Equal(name, new DiskFolder(name).Value);
    }

    [Theory]
    [InlineData("")]
    [InlineData(".")]
    [InlineData("..")]
    [InlineData("shelf/a")]
    [InlineData("/shelf")]
    [InlineData("shelf\0a")]
    public void AFolderIsNeverAWayOutOfTheFolderTheDisksAreUnder(string name)
    {
        Assert.False(DiskFolder.IsUsable(name));
        Assert.ThrowsAny<ArgumentException>(() => new DiskFolder(name));
    }

    [Fact]
    public void AFolderIsNoLongerThanTheColumnThatKeepsIt()
    {
        Assert.True(DiskFolder.IsUsable(new string('a', DiskFolder.MaxLength)));
        Assert.False(DiskFolder.IsUsable(new string('a', DiskFolder.MaxLength + 1)));
        Assert.False(DiskFolder.IsUsable(null));
    }

    [Fact(DisplayName = "the recordings of a found disk are in the folder carina of the disk, under the folder the disks are mounted in")]
    public void TheRecordingsOfADiskAreInItsOwnFolderOfThem()
        => Assert.Equal(
            Path.Combine("/srv/disks", "shelf-a", "carina"),
            new DiskFolder("shelf-a").RoomUnder("/srv/disks"));
}
