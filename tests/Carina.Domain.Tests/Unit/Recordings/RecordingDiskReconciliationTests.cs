using Carina.Domain.Recordings;

namespace Carina.Domain.Tests.Unit.Recordings;

[Trait("Category", "Unit")]
public sealed class RecordingDiskReconciliationTests
{
    private static readonly DateTime Before = new(2026, 9, 2, 9, 0, 0, DateTimeKind.Utc);

    private static readonly DateTime Now = new(2026, 9, 2, 12, 0, 0, DateTimeKind.Utc);

    [Fact(DisplayName = "a disk seen for the first time gets a row, not in use")]
    public void ADiskSeenForTheFirstTimeGetsARow()
    {
        RecordingDiskReconciliation due = RecordingDiskReconciliation.Of([], [Seen("shelf-a-0a1b2c3d", "shelf-a")], Now);

        Assert.Empty(due.Unseated);
        Assert.Equal([("shelf-a-0a1b2c3d", "shelf-a", false, false, Now)], due.Seated.Select(Read));
    }

    [Fact(DisplayName = "the same answer a second time writes nothing")]
    public void TheSameAnswerASecondTimeWritesNothing()
    {
        RecordingDiskReconciliation due = RecordingDiskReconciliation.Of(
            [Row("shelf-a-0a1b2c3d", "shelf-a", inUse: true)],
            [Seen("shelf-a-0a1b2c3d", "shelf-a")],
            Now);

        Assert.True(due.WritesNothing);
        Assert.Empty(due.Unseated);
        Assert.Empty(due.Seated);
    }

    [Fact(DisplayName = "a disk mounted under another folder keeps its row and its switches, and the row names the new folder")]
    public void ADiskMountedUnderAnotherFolderKeepsItsRow()
    {
        RecordingDiskReconciliation due = RecordingDiskReconciliation.Of(
            [Row("shelf-a-0a1b2c3d", "shelf-a", inUse: true, isFixed: true)],
            [Seen("shelf-a-0a1b2c3d", "shelf-z")],
            Now);

        Assert.Empty(due.Unseated);
        Assert.Equal([("shelf-a-0a1b2c3d", "shelf-z", true, true, Now)], due.Seated.Select(Read));
    }

    [Fact(DisplayName = "a folder that now belongs to a disk of another name is taken off the row that held it")]
    public void AFolderThatWentToAnotherDiskIsTakenOffTheRowThatHeldIt()
    {
        RecordingDiskReconciliation due = RecordingDiskReconciliation.Of(
            [Row("old-11223344", "shelf-a", inUse: true)],
            [Seen("new-55667788", "shelf-a")],
            Now);

        Assert.Equal([("old-11223344", null, true, false, Now)], due.Unseated.Select(Read));
        Assert.Equal([("new-55667788", "shelf-a", false, false, Now)], due.Seated.Select(Read));
    }

    [Fact(DisplayName = "two disks that changed places are both taken off their folders before either is given the other's")]
    public void TwoDisksThatChangedPlacesAreBothUnseatedFirst()
    {
        RecordingDiskReconciliation due = RecordingDiskReconciliation.Of(
            [Row("one-11223344", "shelf-a", inUse: true), Row("two-55667788", "shelf-b")],
            [Seen("one-11223344", "shelf-b"), Seen("two-55667788", "shelf-a")],
            Now);

        Assert.Equal(
            [("one-11223344", null, true, false, Now), ("two-55667788", null, false, false, Now)],
            due.Unseated.Select(Read));
        Assert.Equal(
            [("one-11223344", "shelf-b", true, false, Now), ("two-55667788", "shelf-a", false, false, Now)],
            due.Seated.Select(Read));
    }

    [Fact(DisplayName = "a row the answer does not name stays as it is, and so does the row of a root the configuration declares")]
    public void ARowTheAnswerDoesNotNameStaysAsItIs()
    {
        RecordingDiskReconciliation due = RecordingDiskReconciliation.Of(
            [Row("away-11223344", "shelf-a", inUse: true), Row("primary", null, inUse: true)],
            [Seen("shelf-b-55667788", "shelf-b")],
            Now);

        Assert.Empty(due.Unseated);
        Assert.Equal(["shelf-b-55667788"], due.Seated.Select(disk => disk.Name.Value));
    }

    [Fact(DisplayName = "a row that lost its folder gets one again when its disk is seen again")]
    public void ARowThatLostItsFolderGetsOneAgain()
    {
        RecordingDiskReconciliation due = RecordingDiskReconciliation.Of(
            [Row("old-11223344", null, inUse: true)],
            [Seen("old-11223344", "shelf-c")],
            Now);

        Assert.Empty(due.Unseated);
        Assert.Equal([("old-11223344", "shelf-c", true, false, Now)], due.Seated.Select(Read));
    }

    private static DiskSighting Seen(string name, string folder) => new(new OutputRoot(name), new DiskFolder(folder));

    private static RecordingDisk Row(string name, string? folder, bool inUse = false, bool isFixed = false)
        => RecordingDisk.Rehydrate(
            new OutputRoot(name),
            folder is null ? null : new DiskFolder(folder),
            inUse,
            isFixed,
            Before);

    private static (string Name, string? Folder, bool InUse, bool Fixed, DateTime ChangedAt) Read(RecordingDisk disk)
        => (disk.Name.Value, disk.Folder?.Value, disk.InUse, disk.Fixed, disk.ChangedAt);
}
