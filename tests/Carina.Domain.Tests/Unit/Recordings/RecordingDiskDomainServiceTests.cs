using Carina.Domain.Recordings;
using Carina.TestSupport;

namespace Carina.Domain.Tests.Unit.Recordings;

[Trait("Category", "Unit")]
public sealed class RecordingDiskDomainServiceTests
{
    private static readonly CancellationToken Cancel = CancellationToken.None;

    private readonly HeldRecordingDisks table = new();

    private readonly HandTurnedClock clock = new();

    private RecordingDiskDomainService Disks => new(table, new UnguardedWrites(), clock);

    [Fact(DisplayName = "a disk the driver names for the first time is written as one not in use, at the time of the clock handed in")]
    public async Task ADiskNamedForTheFirstTimeIsWritten()
    {
        IReadOnlyList<RecordingDisk> after = await Disks.AbsorbAsync([Seen("shelf-a-0a1b2c3d", "shelf-a")], Cancel);

        Assert.Equal(
            [("shelf-a-0a1b2c3d", "shelf-a", false, false, clock.GetUtcNow().UtcDateTime)],
            after.Select(Read));
        Assert.Equal(after.Select(Read), (await table.ListAsync(Cancel)).Select(Read));
    }

    [Fact(DisplayName = "the same answer arriving twice writes once, and the row keeps the time it was first written")]
    public async Task TheSameAnswerArrivingTwiceWritesOnce()
    {
        await Disks.AbsorbAsync([Seen("shelf-a-0a1b2c3d", "shelf-a")], Cancel);
        int saves = table.Saves;
        DateTime first = clock.GetUtcNow().UtcDateTime;
        clock.Turn(TimeSpan.FromMinutes(5));

        IReadOnlyList<RecordingDisk> after = await Disks.AbsorbAsync([Seen("shelf-a-0a1b2c3d", "shelf-a")], Cancel);

        Assert.Equal(saves, table.Saves);
        Assert.Equal([first], after.Select(disk => disk.ChangedAt));
    }

    [Fact(DisplayName = "an answer naming no found disk, as an older driver gives, writes nothing and leaves the rows as they are")]
    public async Task AnAnswerNamingNoFoundDiskWritesNothing()
    {
        table.Hold(Row("shelf-a-0a1b2c3d", "shelf-a", inUse: true));

        IReadOnlyList<RecordingDisk> after = await Disks.AbsorbAsync([], Cancel);

        Assert.Equal(0, table.Saves);
        Assert.Equal([("shelf-a-0a1b2c3d", "shelf-a", true, false, DateTime.UnixEpoch)], after.Select(Read));
    }

    [Fact(DisplayName = "a folder is taken off the row that held it before the row of the disk now there is given it")]
    public async Task AFolderIsTakenOffBeforeItIsGiven()
    {
        table.Hold(Row("one-11223344", "shelf-a", inUse: true), Row("two-55667788", "shelf-b"));

        IReadOnlyList<RecordingDisk> after = await Disks.AbsorbAsync(
            [Seen("one-11223344", "shelf-b"), Seen("two-55667788", "shelf-a")],
            Cancel);

        Assert.Equal(
            [("one-11223344", "shelf-b", true), ("two-55667788", "shelf-a", false)],
            after.Select(disk => (disk.Name.Value, disk.Folder?.Value, disk.InUse)));
    }

    [Fact(DisplayName = "the table is read and written within one turn, so a switch thrown meanwhile is not written over")]
    public async Task TheTableIsReadAndWrittenWithinOneTurn()
    {
        await Disks.AbsorbAsync([Seen("shelf-a-0a1b2c3d", "shelf-a")], Cancel);

        Assert.Equal(1, table.Turns);
    }

    private static DiskSighting Seen(string name, string folder) => new(new OutputRoot(name), new DiskFolder(folder));

    private static RecordingDisk Row(string name, string? folder, bool inUse = false)
        => RecordingDisk.Rehydrate(
            new OutputRoot(name),
            folder is null ? null : new DiskFolder(folder),
            inUse,
            isFixed: false,
            DateTime.UnixEpoch);

    private static (string Name, string? Folder, bool InUse, bool Fixed, DateTime ChangedAt) Read(RecordingDisk disk)
        => (disk.Name.Value, disk.Folder?.Value, disk.InUse, disk.Fixed, disk.ChangedAt);
}
