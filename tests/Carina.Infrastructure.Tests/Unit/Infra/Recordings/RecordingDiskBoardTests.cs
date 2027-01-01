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
public sealed class RecordingDiskBoardTests
{
    private const long Terabyte = 1_000_000_000_000L;

    private static readonly CancellationToken Cancel = CancellationToken.None;

    private static readonly OutputRoot Configured = RecordingTickFixture.Settings.OutputRoot;

    private static readonly OutputRoot Shelf = new("shelf-a-0a1b2c3d");

    private static readonly OutputRoot Attic = new("attic-b-11223344");

    private readonly RecordingDriver driver = new() { Disks = [] };

    private readonly HeldDriverObservation status = DiskPlacing.ADriverThatChoosesDisks();

    private readonly HeldRecordingDisks disks = new();

    private readonly HeldRecordingMoves moves = new();

    private readonly ShelvedRecordings recordings = new();

    private readonly HeldReservationTicks reservations = new();

    private readonly HeldDiskFolderSight sight = new();

    private readonly HandTurnedClock clock = new();

    private RecordingDiskBoard Board => new(
        new StorageMonitor(driver, clock, StorageMonitorSettings.Default),
        driver,
        status,
        disks,
        moves,
        recordings,
        reservations,
        sight,
        new IntegritySettings { OutputRoots = [new StorageRootPath(new OutputRoot("bulk"), "/made-up/bulk")] },
        new ReservedDiskNames([new OutputRoot("bulk"), Configured], [new OutputRoot("encoded")]),
        RecordingTickFixture.Settings,
        RecordingMoveSettings.Default,
        clock);

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    [Fact(DisplayName = "9.3: the board lists the configured root and the disks the driver found, and says a driver that finds disks does")]
    public async Task TheBoardListsTheConfiguredRootAndTheFoundDisks()
    {
        disks.Hold(RecordingDiskShelf.Row(Shelf.Value, "shelf-a", inUse: true));
        driver.Roots = [DiskPlacing.Room(Configured.Value, 40), Found(Shelf, "shelf-a", 70)];
        driver.Disks = [Disk("shelf-a", 70, Shelf.Value), Disk("attic", 90)];

        DiskBoardRead read = await Board.ReadAsync(Cancel);

        Assert.Equal(DiskBoardStanding.Read, read.Standing);
        Assert.True(read.Board!.CanFind);
        Assert.Equal(
            [
                ("primary", null, DiskState.InUse),
                (Shelf.Value, "shelf-a", DiskState.InUse),
                (null, "attic", DiskState.NotInUse),
            ],
            read.Board.Disks.Select(line => (line.Name?.Value, line.Folder, line.State)));
        Assert.Equal([("attic", false), ("shelf-a", true)], sight.Asked.Order());
    }

    [Fact(DisplayName = "9.3: the board tells a found disk whose mark carries a name this process uses for another place by its folder alone, with the taken name as the reason")]
    public async Task TheBoardSaysWhichFoundDiskCarriesATakenName()
    {
        driver.Roots = [DiskPlacing.Room(Configured.Value, 40)];
        driver.Disks = [Disk("shelf-a", 70, "encoded")];

        DiskBoardRead read = await Board.ReadAsync(Cancel);

        Assert.Equal(
            [("primary", DiskState.InUse, null), (null, DiskState.NotInUse, DiskReason.NameReserved)],
            read.Board!.Disks.Select(line => (line.Name?.Value, line.State, line.Reason)));
    }

    [Fact(DisplayName = "5.2: the next recording goes to the disk in use with the most room, and to the fixed one when one is fixed")]
    public async Task TheNextRecordingGoesToTheRoomiestDiskOrTheFixedOne()
    {
        disks.Hold(RecordingDiskShelf.Row(Shelf.Value, "shelf-a", inUse: true));
        driver.Roots = [DiskPlacing.Room(Configured.Value, 40 * Terabyte), Found(Shelf, "shelf-a", 70 * Terabyte)];
        driver.Disks = [Disk("shelf-a", 70 * Terabyte, Shelf.Value)];

        DiskBoard automatic = (await Board.ReadAsync(Cancel)).Board!;
        disks.Hold(RecordingDisk.Configured(Configured, inUse: true, Now).Pinned(true, Now));
        DiskBoard pinned = (await Board.ReadAsync(Cancel)).Board!;

        Assert.Equal((null, Shelf), (automatic.Fixed, automatic.Next));
        Assert.Equal((Configured, Configured), (pinned.Fixed, pinned.Next));
    }

    [Fact(DisplayName = "5.2: the next recording is weighed by the nearest reservation, so a fixed disk too small for it gives way to another")]
    public async Task TheNextRecordingIsWeighedByTheNearestReservation()
    {
        disks.Hold(
            RecordingDisk.Configured(Configured, inUse: true, Now).Pinned(true, Now),
            RecordingDiskShelf.Row(Shelf.Value, "shelf-a", inUse: true));
        driver.Roots = [DiskPlacing.Room(Configured.Value, 1_000), Found(Shelf, "shelf-a", 70 * Terabyte)];
        driver.Disks = [Disk("shelf-a", 70 * Terabyte, Shelf.Value)];

        DiskBoard idle = (await Board.ReadAsync(Cancel)).Board!;
        reservations.Ticks.Add(RecordingTickFixture.Due(1, Now.AddHours(30), Now.AddHours(31)));
        reservations.Ticks.Add(RecordingTickFixture.Due(2, Now.AddHours(2), Now.AddHours(3)));
        DiskBoard reserved = (await Board.ReadAsync(Cancel)).Board!;

        Assert.Equal(Configured, idle.Next);
        Assert.Equal(Shelf, reserved.Next);
    }

    [Fact(DisplayName = "7.4: a move is said to wait while a recording is about to start, and to move again once the start is further off than the move keeps clear of")]
    public async Task AMoveIsSaidToWaitWhileARecordingIsAboutToStart()
    {
        disks.Hold(RecordingDiskShelf.Row(Shelf.Value, "shelf-a", inUse: true));
        driver.Roots = [DiskPlacing.Room(Configured.Value, 40), Found(Shelf, "shelf-a", 70)];
        driver.Disks = [Disk("shelf-a", 70, Shelf.Value)];
        moves.Hold(RecordingMove.Asked(RecordingId.New(), Configured, Shelf, 1_000, Now));
        reservations.Ticks.Add(RecordingTickFixture.Due(
            1,
            Now + RecordingMoveSettings.Default.ClearOfAStart + TimeSpan.FromMinutes(1),
            Now.AddHours(1)));

        DiskMoveSummary? far = (await Board.ReadAsync(Cancel)).Board!.Disks[0].Move;
        clock.Turn(TimeSpan.FromMinutes(1));
        DiskMoveSummary? near = (await Board.ReadAsync(Cancel)).Board!.Disks[0].Move;

        Assert.Equal(new DiskMoveSummary(Shelf, 1, 0, 0, DiskMoveState.Moving), far);
        Assert.Equal(new DiskMoveSummary(Shelf, 1, 0, 0, DiskMoveState.WaitingForRecording), near);
    }

    [Fact(DisplayName = "7.4: a move is said to wait while a programme is recorded to the disk it leaves")]
    public async Task AMoveIsSaidToWaitWhileAProgrammeIsRecordedToItsDisk()
    {
        driver.Roots = [DiskPlacing.Room(Configured.Value, 40), Found(Shelf, "shelf-a", 70)];
        driver.Disks = [Disk("shelf-a", 70, Shelf.Value)];
        disks.Hold(RecordingDiskShelf.Row(Shelf.Value, "shelf-a", inUse: true));
        moves.Hold(RecordingMove.Asked(RecordingId.New(), Configured, Shelf, 1_000, Now));
        recordings.Rows.Add(RecordingTickFixture.InFlight(Now.AddMinutes(-10), Now.AddMinutes(20)));

        DiskBoard board = (await Board.ReadAsync(Cancel)).Board!;

        Assert.Equal(DiskMoveState.WaitingForRecording, board.Disks[0].Move?.State);
    }

    [Fact(DisplayName = "7.4: a move is not said to wait for a recording that is over and only waits for its file to be weighed, since no programme is recorded to the disk any more")]
    public async Task AMoveIsNotSaidToWaitForARecordingThatOnlyWaitsToBeWeighed()
    {
        driver.Roots = [DiskPlacing.Room(Configured.Value, 40), Found(Shelf, "shelf-a", 70)];
        driver.Disks = [Disk("shelf-a", 70, Shelf.Value)];
        disks.Hold(RecordingDiskShelf.Row(Shelf.Value, "shelf-a", inUse: true));
        moves.Hold(RecordingMove.Asked(RecordingId.New(), Configured, Shelf, 1_000, Now));
        recordings.Rows.Add(RecordingTickFixture.InFlight(Now.AddMinutes(-40), Now.AddMinutes(-10)));

        DiskBoard board = (await Board.ReadAsync(Cancel)).Board!;

        Assert.Equal(DiskMoveState.Moving, board.Disks[0].Move?.State);
    }

    [Fact(DisplayName = "9.3 canFind false: with a driver from before disks were found the board is the configured roots, only the configured one in use, whatever the table says, and the driver is not asked for disks")]
    public async Task WithAnOlderDriverTheBoardIsTheConfiguredRoots()
    {
        status.Current = DiskPlacing.ADriverFromBeforeDisksWereChosen().Current;
        disks.Hold(
            RecordingDisk.Configured(Configured, inUse: false, Now),
            RecordingDiskShelf.Row(Shelf.Value, "shelf-a", inUse: true));
        driver.Roots = [DiskPlacing.Room(Configured.Value, 40), DiskPlacing.Room("bulk", 90)];
        moves.Hold(RecordingMove.Asked(RecordingId.New(), Configured, Shelf, 1_000, Now));

        DiskBoard board = (await Board.ReadAsync(Cancel)).Board!;

        Assert.False(board.CanFind);
        Assert.Equal((null, Configured), (board.Fixed, board.Next));
        Assert.Equal(
            [("primary", true, DiskState.InUse), ("bulk", false, DiskState.NotInUse)],
            board.Disks.Select(line => (line.Name!.Value, line.InUse, line.State)));
        Assert.Null(board.Disks[0].Move);
        Assert.DoesNotContain("disks", driver.Log);
    }

    [Theory(DisplayName = "9.3: a driver that refuses or does not answer, about what is free or about its disks, leaves no board and says which of the two it was")]
    [InlineData(true, true, DiskBoardStanding.DriverRefused)]
    [InlineData(true, false, DiskBoardStanding.DriverUnreachable)]
    [InlineData(false, true, DiskBoardStanding.DriverRefused)]
    [InlineData(false, false, DiskBoardStanding.DriverUnreachable)]
    public async Task ADriverThatDoesNotAnswerLeavesNoBoard(bool aboutStorage, bool refused, DiskBoardStanding standing)
    {
        if (aboutStorage)
        {
            driver.StorageSays = refused
                ? DriverCall<IReadOnlyList<StorageRootDto>>.Refused(new DriverProblem("draining", ["The driver is shutting down."]))
                : DriverCall<IReadOnlyList<StorageRootDto>>.Unreachable("The socket was not there.");
        }
        else
        {
            driver.DisksSay = refused
                ? DriverCall<IReadOnlyList<StorageDiskDto>>.Refused(new DriverProblem("draining", ["The driver is shutting down."]))
                : DriverCall<IReadOnlyList<StorageDiskDto>>.Unreachable("The socket was not there.");
        }

        DiskBoardRead read = await Board.ReadAsync(Cancel);

        Assert.Equal(standing, read.Standing);
        Assert.Null(read.Board);
        Assert.Equal(refused ? "draining: The driver is shutting down." : "The socket was not there.", read.Said);
    }

    [Fact(DisplayName = "9.3: the line of one disk is told by the table alone while the driver does not answer, so a switch thrown then still has an answer")]
    public async Task TheLineOfOneDiskIsToldByTheTableWhileTheDriverDoesNotAnswer()
    {
        disks.Hold(RecordingDiskShelf.Row(Shelf.Value, "shelf-a", inUse: false));
        disks.Tallies = [new DiskTally(Shelf, 3, 900, 0)];
        driver.StorageSays = DriverCall<IReadOnlyList<StorageRootDto>>.Unreachable("The socket was not there.");

        DiskLine line = await Board.LineAsync(Shelf, Cancel);

        Assert.Equal(new DiskLine(Shelf, "shelf-a", false, DiskState.NotInUse, null, 0, 0, 3, 900, 0, null), line);
    }

    [Fact(DisplayName = "4.5: the roots a switch may name without a row are the ones the driver declares without a folder and the ones this process has a path for")]
    public async Task TheRootsASwitchMayNameAreTheDeclaredAndTheMountedOnes()
    {
        driver.Roots = [DiskPlacing.Room(Configured.Value, 40), DiskPlacing.Room("spare", 10), Found(Attic, "attic", 90)];

        ConfiguredRoots answered = await Board.ConfiguredAsync(Cancel);
        driver.StorageSays = DriverCall<IReadOnlyList<StorageRootDto>>.Unreachable("The socket was not there.");
        clock.Turn(TimeSpan.FromMinutes(5));
        ConfiguredRoots unanswered = await Board.ConfiguredAsync(Cancel);

        Assert.Equal(["bulk", "primary", "spare"], answered.All.Select(root => root.Value).Order(StringComparer.Ordinal));
        Assert.Equal(["bulk", "primary"], unanswered.All.Select(root => root.Value).Order(StringComparer.Ordinal));
        Assert.Equal(Configured, answered.ByDefault);
    }

    private static StorageRootDto Found(OutputRoot name, string folder, long free)
        => new() { Name = name.Value, Folder = folder, FreeBytes = free, TotalBytes = 8 * Terabyte, Writable = true };

    private static StorageDiskDto Disk(string folder, long free, string? name = null)
        => new() { Folder = folder, FreeBytes = free, TotalBytes = 8 * Terabyte, Name = name };
}
