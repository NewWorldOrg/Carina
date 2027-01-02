using Carina.Domain.Recordings;

namespace Carina.Domain.Tests.Unit.Recordings;

[Trait("Category", "Unit")]
public sealed class RecordingDiskTests
{
    private static readonly DateTime Noon = new(2026, 9, 2, 12, 0, 0, DateTimeKind.Utc);

    private static readonly OutputRoot Shelf = new("shelf-a-0a1b2c3d");

    [Fact(DisplayName = "a disk the driver found is kept as one no new recording goes to until somebody switches it on")]
    public void ADiskTheDriverFoundIsNotUsedUntilSwitchedOn()
    {
        RecordingDisk found = RecordingDisk.Found(Shelf, new DiskFolder("shelf-a"), Noon);

        Assert.Equal((Shelf, new DiskFolder("shelf-a"), false, false, Noon), Read(found));
    }

    [Fact]
    public void ADiskSeenInAnotherFolderKeepsItsSwitches()
    {
        RecordingDisk used = RecordingDisk.Rehydrate(Shelf, new DiskFolder("shelf-a"), inUse: true, isFixed: true, Noon);

        RecordingDisk moved = used.SeenIn(new DiskFolder("shelf-b"), Noon.AddHours(1));

        Assert.Equal((Shelf, new DiskFolder("shelf-b"), true, true, Noon.AddHours(1)), Read(moved));
        Assert.Equal(new DiskFolder("shelf-a"), used.Folder);
    }

    [Fact]
    public void ADiskWhoseFolderWentToAnotherDiskKeepsItsSwitchesAndNoFolder()
    {
        RecordingDisk used = RecordingDisk.Rehydrate(Shelf, new DiskFolder("shelf-a"), inUse: true, isFixed: false, Noon);

        RecordingDisk unseated = used.WithoutAFolder(Noon.AddHours(1));

        Assert.Equal((Shelf, null, true, false, Noon.AddHours(1)), Read(unseated));
    }

    [Fact(DisplayName = "new recordings are fixed to a disk only while that disk is in use")]
    public void OnlyADiskInUseIsFixed()
        => Assert.Throws<ArgumentException>(
            () => RecordingDisk.Rehydrate(Shelf, null, inUse: false, isFixed: true, Noon));

    [Fact(DisplayName = "4.5: a configured root somebody switched is kept by its name alone, with no folder")]
    public void AConfiguredRootIsKeptWithoutAFolder()
    {
        RecordingDisk configured = RecordingDisk.Configured(new OutputRoot("primary"), inUse: false, Noon);

        Assert.Equal((new OutputRoot("primary"), null, false, false, Noon), Read(configured));
    }

    [Fact(DisplayName = "5.2: switching the fixed disk off takes the fixing with it, so new recordings go back to automatic")]
    public void SwitchingTheFixedDiskOffTakesTheFixingWithIt()
    {
        RecordingDisk pinned = RecordingDisk.Rehydrate(Shelf, new DiskFolder("shelf-a"), inUse: true, isFixed: true, Noon);

        RecordingDisk off = pinned.Switched(false, Noon.AddHours(1));

        Assert.Equal((Shelf, new DiskFolder("shelf-a"), false, false, Noon.AddHours(1)), Read(off));
        Assert.True(pinned.Fixed);
    }

    [Fact]
    public void SwitchingADiskOnKeepsItsFolderAndFixesNothing()
    {
        RecordingDisk found = RecordingDisk.Found(Shelf, new DiskFolder("shelf-a"), Noon);

        Assert.Equal((Shelf, new DiskFolder("shelf-a"), true, false, Noon.AddHours(1)), Read(found.Switched(true, Noon.AddHours(1))));
    }

    [Fact(DisplayName = "5.2: new recordings are fixed to a disk in use and let go of it again")]
    public void ADiskInUseIsFixedAndLetGo()
    {
        RecordingDisk used = RecordingDisk.Rehydrate(Shelf, new DiskFolder("shelf-a"), inUse: true, isFixed: false, Noon);

        RecordingDisk pinned = used.Pinned(true, Noon.AddHours(1));

        Assert.Equal((Shelf, new DiskFolder("shelf-a"), true, true, Noon.AddHours(1)), Read(pinned));
        Assert.Equal((Shelf, new DiskFolder("shelf-a"), true, false, Noon.AddHours(2)), Read(pinned.Pinned(false, Noon.AddHours(2))));
    }

    [Fact(DisplayName = "5.2: a disk that is switched off is not the one new recordings are fixed to")]
    public void ADiskSwitchedOffIsNotFixed()
        => Assert.Throws<ArgumentException>(
            () => RecordingDisk.Found(Shelf, new DiskFolder("shelf-a"), Noon).Pinned(true, Noon));

    [Fact]
    public void TheTimeADiskChangedIsKeptInUtc()
        => Assert.Throws<ArgumentException>(
            () => RecordingDisk.Found(Shelf, new DiskFolder("shelf-a"), DateTime.SpecifyKind(Noon, DateTimeKind.Local)));

    private static (OutputRoot Name, DiskFolder? Folder, bool InUse, bool Fixed, DateTime ChangedAt) Read(RecordingDisk disk)
        => (disk.Name, disk.Folder, disk.InUse, disk.Fixed, disk.ChangedAt);
}
