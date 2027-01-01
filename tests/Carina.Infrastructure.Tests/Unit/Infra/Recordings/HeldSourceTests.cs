using Carina.Domain.Integrity;
using Carina.Domain.Recordings;
using Carina.Infrastructure.Recordings;
using Carina.Infrastructure.Tests.Fixtures.Integrity;
using Carina.Infrastructure.Tests.Fixtures.Recordings;
using Carina.TestSupport;

namespace Carina.Infrastructure.Tests.Unit.Infra.Recordings;

[Trait("Category", "Unit")]
public sealed class HeldSourceTests
{
    private static readonly OutputRoot Shelf = new("shelf-a-0a1b2c3d");

    [Fact(DisplayName = "a recording whose file is there is held as being read from the moment its path is given until the reader lets go")]
    public void ARecordingWhoseFileIsThereIsHeldUntilTheReaderLetsGo()
    {
        using var disks = new TempTree();
        Recording recording = RecordingMatrix.Started(RecordingMatrix.Bulk, 4101);
        disks.Holding("bulk/" + recording.FileName.Value, 7);
        HeldOutputRootMounts mounts = new();
        mounts.Hold(new StorageRootPath(RecordingMatrix.Bulk, disks.Under("bulk")));

        HeldSource? held = HeldSource.Of(mounts, recording);

        Assert.Equal(Path.Combine(disks.Under("bulk"), recording.FileName.Value), held?.Path);
        Assert.True(mounts.Reads.IsBeingRead(recording.Id));

        held?.Dispose();

        Assert.False(mounts.Reads.IsBeingRead(recording.Id));
    }

    [Fact(DisplayName = "a recording whose file is not there, or whose disk nothing places, is held by nobody")]
    public void ARecordingWhoseFileIsNotThereIsHeldByNobody()
    {
        using var disks = new TempTree();
        Recording absent = RecordingMatrix.Started(RecordingMatrix.Bulk, 4102);
        Recording unplaced = RecordingMatrix.Started(RecordingMatrix.Spare, 4103);
        disks.HoldingDirectory("bulk");
        HeldOutputRootMounts mounts = new();
        mounts.Hold(new StorageRootPath(RecordingMatrix.Bulk, disks.Under("bulk")));

        Assert.Null(HeldSource.Of(mounts, absent));
        Assert.Null(HeldSource.Of(mounts, unplaced));
        Assert.False(mounts.Reads.IsBeingRead(absent.Id));
        Assert.False(mounts.Reads.IsBeingRead(unplaced.Id));
    }

    [Fact(DisplayName = "a recording moved after its row was read is held where it is now")]
    public void ARecordingMovedAfterItsRowWasReadIsHeldWhereItIsNow()
    {
        using var disks = new TempTree();
        Recording recording = RecordingMatrix.Started(RecordingMatrix.Bulk, 4104);
        disks.Holding("shelf-a/" + recording.FileName.Value, 7).HoldingDirectory("bulk");
        HeldOutputRootMounts mounts = new();
        mounts.Hold(
            new StorageRootPath(RecordingMatrix.Bulk, disks.Under("bulk")),
            new StorageRootPath(Shelf, disks.Under("shelf-a")));
        mounts.Reads.Moved(recording.Id, RecordingMatrix.Bulk, Shelf);

        using HeldSource? held = HeldSource.Of(mounts, recording);

        Assert.Equal(Path.Combine(disks.Under("shelf-a"), recording.FileName.Value), held?.Path);
    }
}
