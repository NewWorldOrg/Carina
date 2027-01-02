using Carina.Domain.Recordings;
using Carina.TestSupport;

namespace Carina.Domain.Tests.Unit.Recordings;

[Trait("Category", "Unit")]
public sealed class RecordingDiskDomainServiceTests
{
    private static readonly CancellationToken Cancel = CancellationToken.None;

    private static readonly OutputRoot Primary = new("primary");

    private static readonly ConfiguredRoots Known = new(Primary, [Primary, new OutputRoot("bulk")]);

    private static readonly ReservedDiskNames Taken = new(
        [Primary],
        [new OutputRoot("encoded"), new OutputRoot("thumbnails"), new OutputRoot("captions")]);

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

    [Fact(DisplayName = "4.3: a disk the driver has just named is written as one in use, in its folder, whether or not the table knew it")]
    public async Task ADiskTheDriverJustNamedIsWrittenInUse()
    {
        DiskChange used = await Disks.UseAsync(Seen("shelf-a-0a1b2c3d", "shelf-a"), Cancel);

        Assert.Null(used.Refusal);
        Assert.Equal([("shelf-a-0a1b2c3d", "shelf-a", true, false, clock.GetUtcNow().UtcDateTime)], used.Rows.Select(Read));
        Assert.Equal(used.Rows.Select(Read), (await table.ListAsync(Cancel)).Select(Read));
        Assert.Equal(1, table.Turns);
    }

    [Fact(DisplayName = "4.3: asking twice to use the same disk writes it once, and the row keeps the time it was switched on")]
    public async Task AskingTwiceToUseTheSameDiskWritesItOnce()
    {
        await Disks.UseAsync(Seen("shelf-a-0a1b2c3d", "shelf-a"), Cancel);
        int saves = table.Saves;
        DateTime first = clock.GetUtcNow().UtcDateTime;
        clock.Turn(TimeSpan.FromMinutes(5));

        DiskChange again = await Disks.UseAsync(Seen("shelf-a-0a1b2c3d", "shelf-a"), Cancel);

        Assert.Equal(saves, table.Saves);
        Assert.Equal([first], again.Rows.Select(disk => disk.ChangedAt));
    }

    [Fact(DisplayName = "4.3: a disk found earlier and left switched off is switched on where it is, and a disk whose mark was written before the process stopped is too")]
    public async Task ADiskFoundEarlierIsSwitchedOnWhereItIs()
    {
        table.Hold(Row("shelf-a-0a1b2c3d", "shelf-a"), Row("old-11223344", "shelf-b", inUse: true));

        DiskChange used = await Disks.UseAsync(Seen("shelf-a-0a1b2c3d", "shelf-b"), Cancel);

        Assert.Equal(
            [("old-11223344", null, true), ("shelf-a-0a1b2c3d", "shelf-b", true)],
            used.Rows.Select(disk => (disk.Name.Value, disk.Folder?.Value, disk.InUse)));
    }

    [Fact(DisplayName = "9.3: a disk is switched off and on again by its name, within one turn")]
    public async Task ADiskIsSwitchedOffAndOnAgain()
    {
        table.Hold(Row("shelf-a-0a1b2c3d", "shelf-a", inUse: true));

        DiskChange off = await Disks.SwitchAsync(new OutputRoot("shelf-a-0a1b2c3d"), false, Known, Cancel);
        DiskChange on = await Disks.SwitchAsync(new OutputRoot("shelf-a-0a1b2c3d"), true, Known, Cancel);

        Assert.Null(off.Refusal);
        Assert.Equal([("shelf-a-0a1b2c3d", "shelf-a", false)], off.Rows.Select(Switch));
        Assert.Equal([("shelf-a-0a1b2c3d", "shelf-a", true)], on.Rows.Select(Switch));
        Assert.Equal(2, table.Turns);
    }

    [Fact(DisplayName = "9.3: the same switch thrown twice is written once")]
    public async Task TheSameSwitchThrownTwiceIsWrittenOnce()
    {
        table.Hold(Row("shelf-a-0a1b2c3d", "shelf-a", inUse: true));
        await Disks.SwitchAsync(new OutputRoot("shelf-a-0a1b2c3d"), false, Known, Cancel);
        int saves = table.Saves;

        DiskChange again = await Disks.SwitchAsync(new OutputRoot("shelf-a-0a1b2c3d"), false, Known, Cancel);

        Assert.Null(again.Refusal);
        Assert.Equal(saves, table.Saves);
    }

    [Fact(DisplayName = "9.3: a name neither the table nor the settings know is no disk, and nothing is written")]
    public async Task ANameNobodyKnowsIsNoDisk()
    {
        DiskChange switched = await Disks.SwitchAsync(new OutputRoot("nowhere-00000000"), true, Known, Cancel);
        DiskChange pinned = await Disks.FixAsync(new OutputRoot("nowhere-00000000"), Known, Cancel);

        Assert.Equal(DiskChangeRefusal.NoSuchDisk, switched.Refusal);
        Assert.Equal(DiskChangeRefusal.NoSuchDisk, pinned.Refusal);
        Assert.Equal(0, table.Saves);
    }

    [Fact(DisplayName = "4.5: the configured root gets its row when somebody switches it, and not before")]
    public async Task TheConfiguredRootGetsItsRowWhenSomebodySwitchesIt()
    {
        table.Hold(Row("shelf-a-0a1b2c3d", "shelf-a", inUse: true));

        DiskChange off = await Disks.SwitchAsync(Primary, false, Known, Cancel);

        Assert.Null(off.Refusal);
        Assert.Equal([("primary", null, false), ("shelf-a-0a1b2c3d", "shelf-a", true)], off.Rows.Select(Switch));
    }

    [Fact(DisplayName = "4.5: a second configured root that has no row is not in use until somebody switches it on")]
    public async Task ASecondConfiguredRootIsSwitchedOn()
    {
        DiskChange on = await Disks.SwitchAsync(new OutputRoot("bulk"), true, Known, Cancel);

        Assert.Equal([("bulk", null, true)], on.Rows.Select(Switch));
    }

    [Fact(DisplayName = "9.3: the switch that would leave no disk in use is refused as lastOne, the configured root without a row counted as in use")]
    public async Task TheSwitchThatWouldLeaveNoDiskInUseIsRefused()
    {
        table.Hold(Row("shelf-a-0a1b2c3d", "shelf-a", inUse: false));

        DiskChange refused = await Disks.SwitchAsync(Primary, false, Known, Cancel);

        Assert.Equal(DiskChangeRefusal.LastOne, refused.Refusal);
        Assert.Equal(0, table.Saves);
    }

    [Fact(DisplayName = "9.3: the last disk in use is not switched off when the configured root was switched off before it")]
    public async Task TheLastDiskInUseIsNotSwitchedOff()
    {
        table.Hold(Row("primary", null, inUse: false), Row("shelf-a-0a1b2c3d", "shelf-a", inUse: true));

        DiskChange refused = await Disks.SwitchAsync(new OutputRoot("shelf-a-0a1b2c3d"), false, Known, Cancel);

        Assert.Equal(DiskChangeRefusal.LastOne, refused.Refusal);
        Assert.Equal([("primary", null, false), ("shelf-a-0a1b2c3d", "shelf-a", true)], refused.Rows.Select(Switch));
    }

    [Fact(DisplayName = "5.2: new recordings are fixed to one disk in use, and fixing another lets go of the first")]
    public async Task NewRecordingsAreFixedToOneDiskInUse()
    {
        table.Hold(Row("attic-b-11223344", "attic", inUse: true), Row("shelf-a-0a1b2c3d", "shelf-a", inUse: true));

        await Disks.FixAsync(new OutputRoot("shelf-a-0a1b2c3d"), Known, Cancel);
        DiskChange moved = await Disks.FixAsync(new OutputRoot("attic-b-11223344"), Known, Cancel);

        Assert.Null(moved.Refusal);
        Assert.Equal([("attic-b-11223344", true), ("shelf-a-0a1b2c3d", false)], moved.Rows.Select(disk => (disk.Name.Value, disk.Fixed)));
    }

    [Fact(DisplayName = "5.2: fixing the disk that is already the fixed one writes nothing")]
    public async Task FixingTheFixedDiskAgainWritesNothing()
    {
        table.Hold(Row("shelf-a-0a1b2c3d", "shelf-a", inUse: true));
        await Disks.FixAsync(new OutputRoot("shelf-a-0a1b2c3d"), Known, Cancel);
        int saves = table.Saves;

        await Disks.FixAsync(new OutputRoot("shelf-a-0a1b2c3d"), Known, Cancel);

        Assert.Equal(saves, table.Saves);
    }

    [Fact(DisplayName = "5.2: the configured root that has no row is fixed by writing its row, in use")]
    public async Task TheConfiguredRootWithoutARowIsFixed()
    {
        DiskChange pinned = await Disks.FixAsync(Primary, Known, Cancel);

        Assert.Equal([("primary", null, true, true, clock.GetUtcNow().UtcDateTime)], pinned.Rows.Select(Read));
    }

    [Fact(DisplayName = "9.3: a disk that is not in use is not the one new recordings are fixed to")]
    public async Task ADiskNotInUseIsNotFixed()
    {
        table.Hold(Row("shelf-a-0a1b2c3d", "shelf-a", inUse: false));

        DiskChange found = await Disks.FixAsync(new OutputRoot("shelf-a-0a1b2c3d"), Known, Cancel);
        DiskChange configured = await Disks.FixAsync(new OutputRoot("bulk"), Known, Cancel);

        Assert.Equal(DiskChangeRefusal.CannotBeUsed, found.Refusal);
        Assert.Equal(DiskChangeRefusal.CannotBeUsed, configured.Refusal);
        Assert.Equal(0, table.Saves);
    }

    [Fact(DisplayName = "5.2: going back to automatic lets go of the fixed disk and leaves its switch on")]
    public async Task GoingBackToAutomaticLetsGoOfTheFixedDisk()
    {
        table.Hold(Row("shelf-a-0a1b2c3d", "shelf-a", inUse: true));
        await Disks.FixAsync(new OutputRoot("shelf-a-0a1b2c3d"), Known, Cancel);

        DiskChange automatic = await Disks.FixAsync(null, Known, Cancel);
        int saves = table.Saves;
        await Disks.FixAsync(null, Known, Cancel);

        Assert.Equal([("shelf-a-0a1b2c3d", "shelf-a", true)], automatic.Rows.Select(Switch));
        Assert.DoesNotContain(automatic.Rows, disk => disk.Fixed);
        Assert.Equal(saves, table.Saves);
    }

    [Fact(DisplayName = "5.2: switching the fixed disk off goes back to automatic")]
    public async Task SwitchingTheFixedDiskOffGoesBackToAutomatic()
    {
        table.Hold(Row("shelf-a-0a1b2c3d", "shelf-a", inUse: true));
        await Disks.FixAsync(new OutputRoot("shelf-a-0a1b2c3d"), Known, Cancel);

        DiskChange off = await Disks.SwitchAsync(new OutputRoot("shelf-a-0a1b2c3d"), false, Known, Cancel);

        Assert.DoesNotContain(off.Rows, disk => disk.Fixed);
    }

    [Fact(DisplayName = "a disk switched on under a name this process uses for another place is switched off and unfixed, in one turn, and the others are left as they are")]
    public async Task ADiskInUseUnderAnotherPlacesNameIsSwitchedOff()
    {
        table.Hold(
            Row("shelf-a-0a1b2c3d", "shelf-a", inUse: true),
            RecordingDisk.Rehydrate(new OutputRoot("encoded"), new DiskFolder("shelf-b"), true, true, DateTime.UnixEpoch),
            Row("Primary", "shelf-c", inUse: true),
            Row("primary", null, inUse: true));

        IReadOnlyList<RecordingDisk> after = await Disks.SetAsideAsync(Taken, Cancel);

        Assert.Equal(
            [
                ("Primary", "shelf-c", false, false, clock.GetUtcNow().UtcDateTime),
                ("encoded", "shelf-b", false, false, clock.GetUtcNow().UtcDateTime),
                ("primary", null, true, false, DateTime.UnixEpoch),
                ("shelf-a-0a1b2c3d", "shelf-a", true, false, DateTime.UnixEpoch),
            ],
            after.Select(Read));
        Assert.Equal(after.Select(Read), (await table.ListAsync(Cancel)).Select(Read));
        Assert.Equal((1, 1), (table.Turns, table.Saves));
    }

    [Fact(DisplayName = "a table in which no disk is in use under a taken name is not written")]
    public async Task ATableWithNothingToSetAsideIsNotWritten()
    {
        table.Hold(Row("shelf-a-0a1b2c3d", "shelf-a", inUse: true), Row("thumbnails", "shelf-b"), Row("primary", null, inUse: true));

        IReadOnlyList<RecordingDisk> after = await Disks.SetAsideAsync(Taken, Cancel);

        Assert.Equal(0, table.Saves);
        Assert.Equal(["primary", "shelf-a-0a1b2c3d", "thumbnails"], after.Select(disk => disk.Name.Value));
        await Assert.ThrowsAsync<ArgumentNullException>(() => Disks.SetAsideAsync(null!, Cancel));
    }

    private static (string Name, string? Folder, bool InUse) Switch(RecordingDisk disk)
        => (disk.Name.Value, disk.Folder?.Value, disk.InUse);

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
