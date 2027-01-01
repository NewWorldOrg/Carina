using Carina.Domain.Integrity;
using Carina.Domain.Recordings;
using Carina.Infrastructure.Recordings;
using Carina.Infrastructure.Tests.Fixtures;
using Carina.Infrastructure.Tests.Fixtures.Integrity;
using Carina.Infrastructure.Tests.Fixtures.Recordings;
using Carina.TestSupport;

namespace Carina.Infrastructure.Tests.Unit.Infra.Recordings;

[Trait("Category", "Unit")]
public sealed class HeldSourceTests
{
    private static readonly CancellationToken Cancel = CancellationToken.None;

    private static readonly OutputRoot Shelf = new("shelf-a-0a1b2c3d");

    private static BoundedDiskReads Reads => new(TimeProvider.System);

    [Fact(DisplayName = "a recording whose file is there is held as being read from the moment its path is given until the reader lets go")]
    public async Task ARecordingWhoseFileIsThereIsHeldUntilTheReaderLetsGo()
    {
        using var disks = new TempTree();
        Recording recording = RecordingMatrix.Started(RecordingMatrix.Bulk, 4101);
        disks.Holding("bulk/" + recording.FileName.Value, 7);
        HeldOutputRootMounts mounts = new();
        mounts.Hold(new StorageRootPath(RecordingMatrix.Bulk, disks.Under("bulk")));

        HeldSource? held = await HeldSource.OfAsync(mounts, Reads, recording, Cancel);

        Assert.Equal(Path.Combine(disks.Under("bulk"), recording.FileName.Value), held?.Path);
        Assert.True(mounts.Reads.IsBeingRead(recording.Id));

        held?.Dispose();

        Assert.False(mounts.Reads.IsBeingRead(recording.Id));
    }

    [Fact(DisplayName = "a recording whose file is not there, or whose disk nothing places, is held by nobody")]
    public async Task ARecordingWhoseFileIsNotThereIsHeldByNobody()
    {
        using var disks = new TempTree();
        Recording absent = RecordingMatrix.Started(RecordingMatrix.Bulk, 4102);
        Recording unplaced = RecordingMatrix.Started(RecordingMatrix.Spare, 4103);
        disks.HoldingDirectory("bulk");
        HeldOutputRootMounts mounts = new();
        mounts.Hold(new StorageRootPath(RecordingMatrix.Bulk, disks.Under("bulk")));

        Assert.Null(await HeldSource.OfAsync(mounts, Reads, absent, Cancel));
        Assert.Null(await HeldSource.OfAsync(mounts, Reads, unplaced, Cancel));
        Assert.False(mounts.Reads.IsBeingRead(absent.Id));
        Assert.False(mounts.Reads.IsBeingRead(unplaced.Id));
    }

    [Fact(DisplayName = "a recording moved after its row was read is held where it is now")]
    public async Task ARecordingMovedAfterItsRowWasReadIsHeldWhereItIsNow()
    {
        using var disks = new TempTree();
        Recording recording = RecordingMatrix.Started(RecordingMatrix.Bulk, 4104);
        disks.Holding("shelf-a/" + recording.FileName.Value, 7).HoldingDirectory("bulk");
        HeldOutputRootMounts mounts = new();
        mounts.Hold(
            new StorageRootPath(RecordingMatrix.Bulk, disks.Under("bulk")),
            new StorageRootPath(Shelf, disks.Under("shelf-a")));
        mounts.Reads.Moved(recording.Id, RecordingMatrix.Bulk, Shelf);

        using HeldSource? held = await HeldSource.OfAsync(mounts, Reads, recording, Cancel);

        Assert.Equal(Path.Combine(disks.Under("shelf-a"), recording.FileName.Value), held?.Path);
    }

    [Fact(DisplayName = "a recording on a disk that does not answer is held by nobody and nobody waits for it, and one on another disk is held")]
    public async Task ARecordingOnADiskThatDoesNotAnswerIsHeldByNobody()
    {
        using var disks = new TempTree();
        Recording onTheSilentDisk = RecordingMatrix.Started(Shelf, 4105);
        Recording onAnother = RecordingMatrix.Started(RecordingMatrix.Bulk, 4106);
        disks.Holding("shelf-a/" + onTheSilentDisk.FileName.Value, 7).Holding("bulk/" + onAnother.FileName.Value, 7);
        HeldOutputRootMounts mounts = new();
        mounts.Hold(
            new StorageRootPath(RecordingMatrix.Bulk, disks.Under("bulk")),
            new StorageRootPath(Shelf, disks.Under("shelf-a")));
        using DiskThatDoesNotAnswer silent = await DiskThatDoesNotAnswer.OfAsync(Shelf);

        HeldSource? unheld = await HeldSource.OfAsync(mounts, silent.Reads, onTheSilentDisk, Cancel);
        using HeldSource? held = await HeldSource.OfAsync(mounts, silent.Reads, onAnother, Cancel);

        Assert.Null(unheld);
        Assert.False(mounts.Reads.IsBeingRead(onTheSilentDisk.Id));
        Assert.Equal(Path.Combine(disks.Under("bulk"), onAnother.FileName.Value), held?.Path);
    }
}
