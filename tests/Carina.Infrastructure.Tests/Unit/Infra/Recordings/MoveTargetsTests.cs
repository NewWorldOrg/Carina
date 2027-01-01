using Carina.Domain.Driver;
using Carina.Domain.Integrity;
using Carina.Domain.Recordings;
using Carina.Infrastructure.Recordings;
using Carina.Infrastructure.Tests.Fixtures;
using Carina.Infrastructure.Tests.Fixtures.Recordings;
using Carina.TestSupport;

using Puppis.Contracts;

namespace Carina.Infrastructure.Tests.Unit.Infra.Recordings;

[Trait("Category", "Unit")]
public sealed class MoveTargetsTests
{
    private static readonly CancellationToken Cancel = CancellationToken.None;

    private static readonly OutputRoot Configured = RecordingTickFixture.Settings.OutputRoot;

    private static readonly OutputRoot Shelf = new("shelf-a-0a1b2c3d");

    private static readonly OutputRoot Attic = new("attic-b-11223344");

    private readonly RecordingDriver driver = new();

    private readonly HeldDriverObservation status = DiskPlacing.ADriverThatChoosesDisks();

    private readonly HeldRecordingDisks disks = new();

    private readonly ShelvedRecordings recordings = new();

    private readonly HeldOutputRootMounts mounts = new();

    private readonly HeldDiskFolderSight sight = new();

    private readonly HandTurnedClock clock = new();

    private MoveTargets Targets => new(
        new StorageMonitor(driver, clock, StorageMonitorSettings.Default),
        status,
        disks,
        recordings,
        mounts,
        sight,
        RecordingTickFixture.Settings,
        clock);

    [Fact(DisplayName = "9.3: recordings may be moved to the disks in use that the driver can write to and this process can see, each with what is free on it")]
    public async Task TheTargetsAreTheDisksInUseThatCanBeWrittenAndSeen()
    {
        disks.Hold(
            RecordingDiskShelf.Row(Shelf.Value, "shelf", inUse: true),
            RecordingDiskShelf.Row(Attic.Value, "attic", inUse: false),
            RecordingDiskShelf.Row("cellar-c-55667788", "cellar", inUse: true),
            RecordingDiskShelf.Row("loft-d-99aabbcc", "loft", inUse: true),
            RecordingDiskShelf.Row("shed-e-ddeeff00", "shed", inUse: true));
        driver.Roots =
        [
            DiskPlacing.Room(Configured.Value, 40),
            DiskPlacing.Room(Shelf.Value, 70),
            DiskPlacing.Room(Attic.Value, 90),
            DiskPlacing.Room("cellar-c-55667788", 50, writable: false),
            DiskPlacing.Room("loft-d-99aabbcc", 60),
        ];
        mounts.Hold(
            new StorageRootPath(Configured, "/made-up/primary"),
            new StorageRootPath(Shelf, "/made-up/shelf"),
            new StorageRootPath(Attic, "/made-up/attic"),
            new StorageRootPath(new OutputRoot("cellar-c-55667788"), "/made-up/cellar"),
            new StorageRootPath(new OutputRoot("shed-e-ddeeff00"), "/made-up/shed"));

        MoveTargetsRead read = await Targets.ReadAsync(Cancel);

        Assert.Equal(MoveTargetsStanding.Read, read.Standing);
        Assert.Equal(
            [new MoveTarget(Shelf, 70, Int128.Zero), new MoveTarget(Configured, 40, Int128.Zero)],
            read.Targets);
    }

    [Fact(DisplayName = "9.3 cannotBeUsed: a found disk in use whose folder this process does not see now is no target, though the table still says where it was and the driver can write to it; a disk written in the settings has no folder to ask about")]
    public async Task ADiskWhoseFolderTheAppDoesNotSeeIsNoTarget()
    {
        disks.Hold(
            RecordingDiskShelf.Row(Shelf.Value, "shelf", inUse: true),
            RecordingDiskShelf.Row(Attic.Value, "attic", inUse: true));
        driver.Roots =
        [
            DiskPlacing.Room(Configured.Value, 40),
            DiskPlacing.Room(Shelf.Value, 70) with { Folder = "shelf" },
            DiskPlacing.Room(Attic.Value, 90) with { Folder = "attic" },
        ];
        mounts.Hold(
            new StorageRootPath(Configured, "/made-up/primary"),
            new StorageRootPath(Shelf, "/made-up/disks/shelf/carina"),
            new StorageRootPath(Attic, "/made-up/disks/attic/carina"));
        sight.Hidden.Add("shelf");

        MoveTargetsRead read = await Targets.ReadAsync(Cancel);

        Assert.Equal([new MoveTarget(Attic, 90, Int128.Zero), new MoveTarget(Configured, 40, Int128.Zero)], read.Targets);
        Assert.Equal([("attic", true), ("shelf", true)], sight.Asked.Order());
    }

    [Fact(DisplayName = "7.1: what a programme being recorded on a disk will still write, at the heaviest rate until its window ends, is told with that disk")]
    public async Task WhatARecordingWillStillWriteIsToldWithItsDisk()
    {
        driver.Roots = [DiskPlacing.Room(Configured.Value, 40)];
        mounts.Hold(new StorageRootPath(Configured, "/made-up/primary"));
        DateTime now = clock.GetUtcNow().UtcDateTime;
        recordings.Rows.Add(RecordingTickFixture.InFlight(now.AddMinutes(-10), now.AddMinutes(20)));

        MoveTargetsRead read = await Targets.ReadAsync(Cancel);

        Assert.Equal(
            RecordingDemand.AtTheHeaviestRate(now.AddMinutes(-10), now.AddMinutes(20)).HeaviestBytes(now),
            Assert.Single(read.Targets).StillToBeWritten);
        Assert.True(Assert.Single(read.Targets).StillToBeWritten > 0);
    }

    [Fact(DisplayName = "9.3 notSupported: a driver that does not declare recordingDisks moves nothing, so there is no disk to move to and the driver is not asked")]
    public async Task AnOlderDriverHasNoTargets()
    {
        status.Current = DiskPlacing.ADriverFromBeforeDisksWereChosen().Current;
        driver.Roots = [DiskPlacing.Room(Configured.Value, 40)];

        MoveTargetsRead read = await Targets.ReadAsync(Cancel);

        Assert.Equal((MoveTargetsStanding.NotSupported, 0), (read.Standing, read.Targets.Count));
    }

    [Theory(DisplayName = "9.3: a driver that refuses or does not answer what is free leaves no targets and says which of the two it was")]
    [InlineData(true, MoveTargetsStanding.DriverRefused)]
    [InlineData(false, MoveTargetsStanding.DriverUnreachable)]
    public async Task ADriverThatDoesNotSayWhatIsFreeLeavesNoTargets(bool refused, MoveTargetsStanding standing)
    {
        driver.StorageSays = refused
            ? DriverCall<IReadOnlyList<StorageRootDto>>.Refused(new DriverProblem("draining", ["The driver is shutting down."]))
            : DriverCall<IReadOnlyList<StorageRootDto>>.Unreachable("The socket was not there.");

        MoveTargetsRead read = await Targets.ReadAsync(Cancel);

        Assert.Equal((standing, 0), (read.Standing, read.Targets.Count));
    }
}
