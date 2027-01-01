using Carina.Domain.Recordings;
using Carina.Infrastructure.Recordings;
using Carina.Infrastructure.Tests.Fixtures.Recordings;
using Carina.TestSupport;

namespace Carina.Infrastructure.Tests.Unit.Infra.Recordings;

[Trait("Category", "Unit")]
public sealed class LocalDiskFolderSightTests : IDisposable
{
    private static readonly CancellationToken Cancel = CancellationToken.None;

    private readonly string under = Directory.CreateTempSubdirectory("carina-disks").FullName;

    private LocalDiskFolderSight Sight
        => new(RecordingTickFixture.Settings with { DisksFolder = under }, new BoundedDiskReads(new HandTurnedClock()));

    public void Dispose() => Directory.Delete(under, recursive: true);

    [Fact(DisplayName = "4.5: a disk nobody prepared is seen when its folder is under the folder of disks this process was given")]
    public async Task ADiskNobodyPreparedIsSeenByItsFolder()
    {
        Directory.CreateDirectory(Path.Combine(under, "shelf-a"));

        Assert.True(await Sight.SeesAsync(new DiskFolder("shelf-a"), prepared: false, Cancel));
        Assert.False(await Sight.SeesAsync(new DiskFolder("shelf-b"), prepared: false, Cancel));
    }

    [Fact(DisplayName = "4.5: a prepared disk is seen only when the room the driver made on it is there, so an empty folder standing where the disk should be mounted is not taken for it")]
    public async Task APreparedDiskIsSeenByTheRoomTheDriverMade()
    {
        Directory.CreateDirectory(Path.Combine(under, "shelf-a"));
        Directory.CreateDirectory(Path.Combine(under, "shelf-b", DiskFolder.RoomOfRecordings));

        Assert.False(await Sight.SeesAsync(new DiskFolder("shelf-a"), prepared: true, Cancel));
        Assert.True(await Sight.SeesAsync(new DiskFolder("shelf-b"), prepared: true, Cancel));
    }

    [Fact(DisplayName = "4.5: a folder of disks this process was not given sees no disk")]
    public async Task AFolderOfDisksThatIsNotThereSeesNoDisk()
    {
        LocalDiskFolderSight nowhere = new(
            RecordingTickFixture.Settings with { DisksFolder = Path.Combine(under, "not-given") },
            new BoundedDiskReads(new HandTurnedClock()));

        Assert.False(await nowhere.SeesAsync(new DiskFolder("shelf-a"), prepared: false, Cancel));
    }
}
