using Carina.Domain.Recordings;
using Carina.Infrastructure.Recordings;
using Carina.Infrastructure.Tests.Fixtures;

using Npgsql;

using Puppis.Contracts;

namespace Carina.Infrastructure.Tests.Unit.Infra.Recordings;

[Trait("Category", "Unit")]
public sealed class KnownRecordingDisksTests
{
    private static readonly CancellationToken Cancel = CancellationToken.None;

    private static readonly ReservedDiskNames Taken = new(
        [new OutputRoot("primary")],
        [new OutputRoot("encoded"), new OutputRoot("thumbnails"), new OutputRoot("captions")]);

    [Fact(DisplayName = "what the table holds when the process starts is read once and held in memory")]
    public async Task WhatTheTableHoldsAtTheStartIsHeldInMemory()
    {
        await using RecordingDiskShelf shelf = new();
        shelf.Table.Hold(RecordingDiskShelf.Row("shelf-a-0a1b2c3d", "shelf-a", inUse: true));
        KnownRecordingDisks disks = shelf.Keeper("primary");

        await disks.StartAsync(Cancel);

        Assert.Equal([("shelf-a-0a1b2c3d", "shelf-a", true)], disks.Held.Select(RecordingDiskShelf.Read));
        Assert.Equal(1, shelf.Table.Reads);
    }

    [Fact(DisplayName = "before the table has been read nothing is held")]
    public async Task BeforeTheTableHasBeenReadNothingIsHeld()
    {
        await using RecordingDiskShelf shelf = new();
        shelf.Table.Hold(RecordingDiskShelf.Row("shelf-a-0a1b2c3d", "shelf-a"));

        Assert.Empty(shelf.Keeper("primary").Held);
    }

    [Fact(DisplayName = "an answer that names a disk for the first time writes its row as one not in use, and memory holds what was written")]
    public async Task AnAnswerThatNamesADiskForTheFirstTimeWritesItsRow()
    {
        await using RecordingDiskShelf shelf = new();
        KnownRecordingDisks disks = shelf.Keeper("primary");
        await disks.StartAsync(Cancel);

        await disks.StorageAnsweredAsync(
            [RecordingDiskShelf.Configured("primary"), RecordingDiskShelf.Found("shelf-a-0a1b2c3d", "shelf-a")],
            Cancel);

        Assert.Equal([("shelf-a-0a1b2c3d", "shelf-a", false)], disks.Held.Select(RecordingDiskShelf.Read));
        Assert.Equal(disks.Held.Select(RecordingDiskShelf.Read), (await shelf.Table.ListAsync(Cancel)).Select(RecordingDiskShelf.Read));
    }

    [Fact(DisplayName = "9.3: a row somebody wrote through the API is held in memory once the table is read again, so its path is known without waiting for the driver's next answer")]
    public async Task ARowWrittenThroughTheApiIsHeldOnceTheTableIsReadAgain()
    {
        await using RecordingDiskShelf shelf = new();
        KnownRecordingDisks disks = shelf.Keeper("primary");
        await disks.StartAsync(Cancel);
        shelf.Table.Hold(RecordingDiskShelf.Row("shelf-a-0a1b2c3d", "shelf-a", inUse: true));

        Assert.Empty(disks.Held);

        await disks.ReadAgainAsync(Cancel);

        Assert.Equal([("shelf-a-0a1b2c3d", "shelf-a", true)], disks.Held.Select(RecordingDiskShelf.Read));
    }

    [Fact(DisplayName = "the same answer arriving twice is settled against memory the second time: the table is neither read nor written")]
    public async Task TheSameAnswerArrivingTwiceTouchesTheTableOnce()
    {
        await using RecordingDiskShelf shelf = new();
        KnownRecordingDisks disks = shelf.Keeper("primary");
        await disks.StartAsync(Cancel);
        IReadOnlyList<StorageRootDto> answered =
            [RecordingDiskShelf.Configured("primary"), RecordingDiskShelf.Found("shelf-a-0a1b2c3d", "shelf-a")];
        await disks.StorageAnsweredAsync(answered, Cancel);
        (int Reads, int Saves, int Turns) before = (shelf.Table.Reads, shelf.Table.Saves, shelf.Table.Turns);

        await disks.StorageAnsweredAsync(answered, Cancel);

        Assert.Equal(before, (shelf.Table.Reads, shelf.Table.Saves, shelf.Table.Turns));
    }

    [Fact(DisplayName = "the answer of an older driver, which carries no folder, neither reads nor writes the table")]
    public async Task TheAnswerOfAnOlderDriverTouchesNothing()
    {
        await using RecordingDiskShelf shelf = new();
        KnownRecordingDisks disks = shelf.Keeper("primary");

        await disks.StorageAnsweredAsync(
            [RecordingDiskShelf.Configured("primary"), RecordingDiskShelf.Configured("bulk")],
            Cancel);

        Assert.Equal((0, 0, 0), (shelf.Table.Reads, shelf.Table.Saves, shelf.Table.Turns));
        Assert.Empty(disks.Held);
    }

    [Fact(DisplayName = "a disk whose mark carries the name of a configured root gets no row, so the configured root keeps its path and its standing")]
    public async Task ADiskMarkedWithAConfiguredNameGetsNoRow()
    {
        await using RecordingDiskShelf shelf = new();
        KnownRecordingDisks disks = shelf.Keeper("primary");
        await disks.StartAsync(Cancel);

        await disks.DisksAnsweredAsync(
            [
                new StorageDiskDto { Folder = "shelf-a", FreeBytes = 5, TotalBytes = 9, Name = "primary", Problem = DiskProblems.Unmeasured },
                new StorageDiskDto { Folder = "shelf-b", FreeBytes = 5, TotalBytes = 9, Name = "shelf-b-0a1b2c3d" },
                new StorageDiskDto { Folder = "shelf-c", FreeBytes = 5, TotalBytes = 9 },
            ],
            Cancel);

        Assert.Equal([("shelf-b-0a1b2c3d", "shelf-b", false)], disks.Held.Select(RecordingDiskShelf.Read));
    }

    [Theory(DisplayName = "a disk whose mark carries a name this process uses for another place, or one differing from a name it uses only by case, gets no row")]
    [InlineData("encoded")]
    [InlineData("thumbnails")]
    [InlineData("captions")]
    [InlineData("Thumbnails")]
    [InlineData("Primary")]
    public async Task ADiskMarkedWithANameOfAnotherPlaceGetsNoRow(string marked)
    {
        await using RecordingDiskShelf shelf = new();
        KnownRecordingDisks disks = shelf.Keeper(Taken);
        await disks.StartAsync(Cancel);

        await disks.DisksAnsweredAsync(
            [
                new StorageDiskDto { Folder = "shelf-a", FreeBytes = 5, TotalBytes = 9, Name = marked },
                new StorageDiskDto { Folder = "shelf-b", FreeBytes = 5, TotalBytes = 9, Name = "shelf-b-0a1b2c3d" },
            ],
            Cancel);
        await disks.StorageAnsweredAsync([RecordingDiskShelf.Found(marked, "shelf-a")], Cancel);

        Assert.Equal([("shelf-b-0a1b2c3d", "shelf-b", false)], disks.Held.Select(RecordingDiskShelf.Read));
        Assert.Equal(["shelf-b-0a1b2c3d"], (await shelf.Table.ListAsync(Cancel)).Select(row => row.Name.Value));
    }

    [Fact(DisplayName = "a row switched on earlier under a name this process now uses for another place is switched off when the table is read, and memory holds it so")]
    public async Task ARowInUseUnderATakenNameIsSwitchedOffWhenTheTableIsRead()
    {
        await using RecordingDiskShelf shelf = new();
        shelf.Table.Hold(
            RecordingDiskShelf.Row("encoded", "shelf-a", inUse: true),
            RecordingDiskShelf.Row("shelf-b-0a1b2c3d", "shelf-b", inUse: true));
        KnownRecordingDisks disks = shelf.Keeper(Taken);

        await disks.StartAsync(Cancel);

        Assert.Equal(
            [("encoded", "shelf-a", false), ("shelf-b-0a1b2c3d", "shelf-b", true)],
            disks.Held.Select(RecordingDiskShelf.Read));
        Assert.Equal(disks.Held.Select(RecordingDiskShelf.Read), (await shelf.Table.ListAsync(Cancel)).Select(RecordingDiskShelf.Read));
        Assert.Equal(1, shelf.Table.Saves);
    }

    [Fact(DisplayName = "a folder that now belongs to another name leaves the old row without a folder and keeps whether it was in use")]
    public async Task AFolderThatNowBelongsToAnotherNameLeavesTheOldRowWithoutOne()
    {
        await using RecordingDiskShelf shelf = new();
        shelf.Table.Hold(RecordingDiskShelf.Row("old-11223344", "shelf-a", inUse: true));
        KnownRecordingDisks disks = shelf.Keeper("primary");
        await disks.StartAsync(Cancel);

        await disks.StorageAnsweredAsync([RecordingDiskShelf.Found("new-55667788", "shelf-a")], Cancel);

        Assert.Equal(
            [("new-55667788", "shelf-a", false), ("old-11223344", null, true)],
            disks.Held.Select(RecordingDiskShelf.Read));
    }

    [Fact(DisplayName = "a table that could not be read at the start does not stop the start, and is read when the next answer names a disk")]
    public async Task ATableThatCouldNotBeReadAtTheStartIsReadWithTheNextAnswer()
    {
        await using RecordingDiskShelf shelf = new();
        shelf.Table.Hold(RecordingDiskShelf.Row("shelf-a-0a1b2c3d", "shelf-a", inUse: true));
        shelf.Table.FailingToRead = new NpgsqlException("The database was not there.");
        KnownRecordingDisks disks = shelf.Keeper("primary");

        await disks.StartAsync(Cancel);
        bool heldNothing = disks.Held.Count is 0;
        shelf.Table.FailingToRead = null;
        await disks.StorageAnsweredAsync([RecordingDiskShelf.Found("shelf-b-0a1b2c3d", "shelf-b")], Cancel);

        Assert.True(heldNothing);
        Assert.Equal(
            [("shelf-a-0a1b2c3d", "shelf-a", true), ("shelf-b-0a1b2c3d", "shelf-b", false)],
            disks.Held.Select(RecordingDiskShelf.Read));
    }

    [Fact(DisplayName = "a write the database refuses is not thrown at whoever asked the driver, leaves memory as it was, and is made when the same answer next arrives")]
    public async Task AWriteTheDatabaseRefusesIsMadeWhenTheAnswerNextArrives()
    {
        await using RecordingDiskShelf shelf = new();
        KnownRecordingDisks disks = shelf.Keeper("primary");
        await disks.StartAsync(Cancel);
        IReadOnlyList<StorageRootDto> answered = [RecordingDiskShelf.Found("shelf-a-0a1b2c3d", "shelf-a")];
        shelf.Table.FailingToRead = new NpgsqlException("The database went away.");

        await disks.StorageAnsweredAsync(answered, Cancel);
        bool heldNothing = disks.Held.Count is 0;
        shelf.Table.FailingToRead = null;
        await disks.StorageAnsweredAsync(answered, Cancel);

        Assert.True(heldNothing);
        Assert.Equal([("shelf-a-0a1b2c3d", "shelf-a", false)], disks.Held.Select(RecordingDiskShelf.Read));
    }

    [Fact(DisplayName = "a process that stopped right after the row was written starts again holding the same row")]
    public async Task AProcessThatStoppedRightAfterTheWriteStartsAgainHoldingTheSameRow()
    {
        await using RecordingDiskShelf shelf = new();
        KnownRecordingDisks stopped = shelf.Keeper("primary");
        await stopped.StartAsync(Cancel);
        await stopped.StorageAnsweredAsync([RecordingDiskShelf.Found("shelf-a-0a1b2c3d", "shelf-a")], Cancel);
        int saves = shelf.Table.Saves;

        KnownRecordingDisks started = shelf.Keeper("primary");
        await started.StartAsync(Cancel);
        await started.StorageAnsweredAsync([RecordingDiskShelf.Found("shelf-a-0a1b2c3d", "shelf-a")], Cancel);

        Assert.Equal(stopped.Held.Select(RecordingDiskShelf.Read), started.Held.Select(RecordingDiskShelf.Read));
        Assert.Equal(saves, shelf.Table.Saves);
    }

    [Fact(DisplayName = "an answer that is cancelled is given up, not swallowed")]
    public async Task AnAnswerThatIsCancelledIsGivenUp()
    {
        await using RecordingDiskShelf shelf = new();
        KnownRecordingDisks disks = shelf.Keeper("primary");
        using CancellationTokenSource cancelled = new();
        await cancelled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => disks.StorageAnsweredAsync([RecordingDiskShelf.Found("shelf-a-0a1b2c3d", "shelf-a")], cancelled.Token));
    }
}
