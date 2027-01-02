using Carina.Domain.Recordings;

using Puppis.Contracts;

namespace Carina.Domain.Tests.Unit.Recordings;

[Trait("Category", "Unit")]
public sealed class DiskSightingsTests
{
    [Fact(DisplayName = "of the roots the driver measures, only those it says the folder of are disks it found")]
    public void OnlyARootWithAFolderIsADiskTheDriverFound()
    {
        IReadOnlyList<DiskSighting> seen = DiskSightings.In(
        [
            new StorageRootDto { Name = "primary", FreeBytes = 10, TotalBytes = 20, Writable = true },
            new StorageRootDto { Name = "shelf-a-0a1b2c3d", Folder = "shelf-a" },
        ]);

        Assert.Equal([new DiskSighting(new OutputRoot("shelf-a-0a1b2c3d"), new DiskFolder("shelf-a"))], seen);
    }

    [Fact(DisplayName = "an older driver names no folder, so its answer holds no found disk")]
    public void AnAnswerWithoutFoldersHoldsNoFoundDisk()
        => Assert.Empty(DiskSightings.In([new StorageRootDto { Name = "primary" }, new StorageRootDto { Name = "bulk" }]));

    [Fact(DisplayName = "of the disks the driver lists, only those that carry a mark have a name to keep")]
    public void OnlyADiskThatCarriesAMarkHasAName()
    {
        IReadOnlyList<DiskSighting> seen = DiskSightings.In(
        [
            new StorageDiskDto { Folder = "shelf-a", Name = "shelf-a-0a1b2c3d", Problem = DiskProblems.NoRoomLeft },
            new StorageDiskDto { Folder = "shelf-b" },
        ]);

        Assert.Equal([new DiskSighting(new OutputRoot("shelf-a-0a1b2c3d"), new DiskFolder("shelf-a"))], seen);
    }

    [Fact(DisplayName = "a name two disks carry leads to neither of them")]
    public void ANameTwoDisksCarryLeadsToNeither()
    {
        IReadOnlyList<DiskSighting> seen = DiskSightings.In(
        [
            new StorageDiskDto { Folder = "shelf-a", Name = "twin-0a1b2c3d" },
            new StorageDiskDto { Folder = "shelf-b", Name = "twin-0a1b2c3d", Problem = DiskProblems.NameUsedTwice },
            new StorageDiskDto { Folder = "shelf-c", Name = "shelf-c-11223344" },
        ]);

        Assert.Equal([new DiskSighting(new OutputRoot("shelf-c-11223344"), new DiskFolder("shelf-c"))], seen);
    }

    [Fact(DisplayName = "a found disk whose mark carries the name of a root the driver declares is not a sighting of that root")]
    public void ADiskCarryingTheNameOfADeclaredRootIsLeftOut()
    {
        Assert.Empty(DiskSightings.In(
        [
            new StorageRootDto { Name = "primary", FreeBytes = 10, TotalBytes = 20, Writable = true },
            new StorageRootDto { Name = "primary", Folder = "shelf-a" },
        ]));
        Assert.Empty(DiskSightings.In(
            [new StorageDiskDto { Folder = "shelf-a", Name = "primary", Problem = DiskProblems.NameUsedTwice }]));
    }

    [Theory(DisplayName = "a name or a folder no path can be made of is left out rather than kept")]
    [InlineData("shelf a", "shelf-a")]
    [InlineData("../primary", "shelf-a")]
    [InlineData("shelf-a-0a1b2c3d", "../primary")]
    [InlineData("shelf-a-0a1b2c3d", "..")]
    [InlineData("shelf-a-0a1b2c3d", "")]
    public void WhatNoPathCanBeMadeOfIsLeftOut(string name, string folder)
    {
        Assert.Empty(DiskSightings.In([new StorageRootDto { Name = name, Folder = folder }]));
        Assert.Empty(DiskSightings.In([new StorageDiskDto { Name = name, Folder = folder }]));
    }
}
