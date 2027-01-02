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

    private readonly EncodesUnderWay encodes = new();

    private readonly HeldOutputRootMounts mounts = new();

    private readonly CheckWatch checks = new();

    private readonly RecordingMoveMemory memory = new();

    private readonly HeldDiskFolderSight sight = new();

    private readonly HandTurnedClock clock = new();

    private static IntegritySettings Mounted
        => new() { OutputRoots = [new StorageRootPath(new OutputRoot("bulk"), "/made-up/bulk")] };

    private RecordingDiskBoard Board => new(
        new StorageMonitor(driver, clock, StorageMonitorSettings.Default),
        driver,
        status,
        disks,
        moves,
        recordings,
        reservations,
        encodes,
        mounts,
        checks,
        memory,
        new DisksInSight(sight, Mounted),
        Mounted,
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
        Assert.Equal(new DiskMoveSummary(Shelf, 1, 0, 0, DiskMoveState.WaitingForAStart), near);
    }

    [Theory(DisplayName = "7.4: what holds the recordings left on a disk is read from where the round reads it — the encodes and the reads of them, the ledger check, what the driver measures and what this process sees")]
    [InlineData("nothing", DiskMoveState.Moving)]
    [InlineData("encoded", DiskMoveState.WaitingForUse)]
    [InlineData("read", DiskMoveState.WaitingForUse)]
    [InlineData("checked", DiskMoveState.WaitingForCheck)]
    [InlineData("source away", DiskMoveState.WaitingForDisk)]
    [InlineData("target away", DiskMoveState.WaitingForDisk)]
    [InlineData("target unmeasured", DiskMoveState.WaitingForDisk)]
    [InlineData("encoded out of sight", DiskMoveState.WaitingForDisk)]
    [InlineData("source out of sight", DiskMoveState.Moving)]
    [InlineData("target out of sight", DiskMoveState.WaitingForDisk)]
    [InlineData("turned away", DiskMoveState.WaitingForDisk)]
    [InlineData("rested", DiskMoveState.Moving)]
    public async Task WhatHoldsAMoveIsReadWhereTheRoundReadsIt(string because, DiskMoveState state)
    {
        RecordingMove waiting = RecordingMove.Asked(RecordingId.New(), Shelf, Attic, 1_000, Now);
        disks.Hold(
            RecordingDiskShelf.Row(Shelf.Value, "shelf-a", inUse: true),
            RecordingDiskShelf.Row(Attic.Value, "attic-b", inUse: true));
        moves.Hold(waiting);
        driver.Roots =
        [
            DiskPlacing.Room(Configured.Value, 40),
            .. because == "source away" ? [] : (StorageRootDto[])[Found(Shelf, "shelf-a", 70)],
            .. because == "target away"
                ? []
                : (StorageRootDto[])[Found(Attic, "attic-b", 90) with { TotalBytes = because == "target unmeasured" ? 0 : 90 }],
        ];
        driver.Disks = [Disk("shelf-a", 70, Shelf.Value), Disk("attic-b", 90, Attic.Value)];
        checks.IsRunning = because == "checked";
        using IDisposable? reading = because == "read" ? mounts.Reads.Begin(waiting.RecordingId, Shelf) : null;

        if (because.StartsWith("encoded", StringComparison.Ordinal))
        {
            encodes.UnderWay.Add(waiting.RecordingId);
        }

        if (because.EndsWith("out of sight", StringComparison.Ordinal))
        {
            sight.Hidden.Add(because == "target out of sight" ? "attic-b" : "shelf-a");
        }

        if (because is "turned away" or "rested")
        {
            memory.TurnedAway(waiting, MoveHold.Disk, clock.GetUtcNow());
            clock.Turn(because == "rested" ? RecordingMoveSettings.Default.RestAfterBeingPutBack : TimeSpan.FromSeconds(1));
        }

        DiskBoard board = (await Board.ReadAsync(Cancel)).Board!;

        Assert.Equal(state, board.Disks.Single(line => Shelf.Equals(line.Name)).Move?.State);
    }

    [Theory(DisplayName = "9.3: the board says a disk is moving exactly when the next round of the moves goes on with one of its recordings, and otherwise names what the round waits for")]
    [InlineData("nothing", DiskMoveState.Moving)]
    [InlineData("start near", DiskMoveState.WaitingForAStart)]
    [InlineData("source written", DiskMoveState.WaitingForRecording)]
    [InlineData("target written", DiskMoveState.WaitingForRecording)]
    [InlineData("third disk written", DiskMoveState.Moving)]
    [InlineData("another not concluded", DiskMoveState.Moving)]
    [InlineData("not concluded", DiskMoveState.WaitingForRecording)]
    [InlineData("checked", DiskMoveState.WaitingForCheck)]
    [InlineData("encoded", DiskMoveState.WaitingForUse)]
    [InlineData("read", DiskMoveState.WaitingForUse)]
    [InlineData("source away", DiskMoveState.WaitingForDisk)]
    [InlineData("target away", DiskMoveState.WaitingForDisk)]
    [InlineData("target unmeasured", DiskMoveState.WaitingForDisk)]
    [InlineData("target just back", DiskMoveState.WaitingForDisk)]
    [InlineData("target back and rested", DiskMoveState.Moving)]
    [InlineData("found target", DiskMoveState.Moving)]
    [InlineData("found target away", DiskMoveState.WaitingForDisk)]
    [InlineData("found target out of sight", DiskMoveState.WaitingForDisk)]
    [InlineData("found target out of sight and encoded", DiskMoveState.WaitingForDisk)]
    [InlineData("found target out of sight and start near", DiskMoveState.WaitingForDisk)]
    [InlineData("found target just seen again", DiskMoveState.WaitingForDisk)]
    [InlineData("found target seen again and rested", DiskMoveState.Moving)]
    [InlineData("another copied", DiskMoveState.WaitingForAnotherMove)]
    [InlineData("copied", DiskMoveState.Moving)]
    [InlineData("copied and checked", DiskMoveState.Moving)]
    [InlineData("copied and read", DiskMoveState.Moving)]
    [InlineData("copied and start near", DiskMoveState.WaitingForAStart)]
    [InlineData("copied and target written", DiskMoveState.WaitingForRecording)]
    [InlineData("copied and source away", DiskMoveState.WaitingForDisk)]
    [InlineData("copied and target away", DiskMoveState.WaitingForDisk)]
    [InlineData("copied and source unmeasured", DiskMoveState.Moving)]
    [InlineData("copied and target unmeasured", DiskMoveState.Moving)]
    [InlineData("copied and found target out of sight", DiskMoveState.Moving)]
    [InlineData("copied and stopped for a start called off since", DiskMoveState.WaitingForAStart)]
    [InlineData("switched", DiskMoveState.Moving)]
    [InlineData("switched and start near", DiskMoveState.Moving)]
    [InlineData("switched and checked", DiskMoveState.WaitingForCheck)]
    [InlineData("switched and encoded", DiskMoveState.WaitingForUse)]
    [InlineData("switched and source away", DiskMoveState.WaitingForDisk)]
    [InlineData("switched and source unmeasured", DiskMoveState.WaitingForDisk)]
    [InlineData("switched and found target out of sight", DiskMoveState.Moving)]
    [InlineData("switched and old file kept", DiskMoveState.WaitingForDisk)]
    [InlineData("switched and old file kept until now", DiskMoveState.Moving)]
    public async Task TheBoardSaysMovingExactlyWhenTheRoundGoesOn(string scene, DiskMoveState state)
    {
        using RecordingMoveHarness harness = new();
        Recording moved = scene == "not concluded"
            ? harness.OverAndUnweighed(RecordingMoveHarness.Bulk)
            : harness.Kept(RecordingMoveHarness.Bulk);
        using IDisposable? reading = await ArrangedAsync(harness, moved, scene);
        RecordingMoveStep before = harness.Row(moved).Step;

        DiskBoard board = (await (await BoardOfAsync(harness)).ReadAsync(Cancel)).Board!;
        await harness.TickAsync();

        RecordingMoveStep after = harness.Row(moved).Step;
        bool wentOn = after > before || after is RecordingMoveStep.Copying;

        Assert.Equal(state, board.Disks.Single(line => RecordingMoveHarness.Bulk.Equals(line.Name)).Move?.State);
        Assert.Equal(state is DiskMoveState.Moving, wentOn);
    }

    [Fact(DisplayName = "9.3: the encodes of the recordings being moved are asked for once for the whole board, and not at all while nothing is moved")]
    public async Task TheEncodesAreAskedForOnceForTheWholeBoard()
    {
        driver.Roots = [DiskPlacing.Room(Configured.Value, 40), Found(Shelf, "shelf-a", 70)];
        RecordingMove failed = RecordingMove.Asked(RecordingId.New(), Configured, Shelf, 1_000, Now).GivenUp("mismatch", Now);
        moves.Hold(failed);

        await Board.ReadAsync(Cancel);

        Assert.Empty(encodes.AskedAtOnce);

        RecordingMove first = RecordingMove.Asked(RecordingId.New(), Configured, Shelf, 1_000, Now);
        RecordingMove second = RecordingMove.Asked(RecordingId.New(), Shelf, Configured, 1_000, Now);
        moves.Hold(first, second);

        await Board.ReadAsync(Cancel);

        Assert.Equal(
            new HashSet<RecordingId> { first.RecordingId, second.RecordingId },
            Assert.Single(encodes.AskedAtOnce).ToHashSet());
    }

    [Fact(DisplayName = "9.3: a disk that is away and switched off stays on the board as missing while a move leaves it or goes to it, and goes once no move needs it")]
    public async Task ADiskSwitchedOffAndAwayStaysWhileAMoveNeedsIt()
    {
        disks.Hold(
            RecordingDiskShelf.Row(Shelf.Value, "shelf-a", inUse: false),
            RecordingDiskShelf.Row(Attic.Value, "attic-b", inUse: false));
        driver.Roots = [DiskPlacing.Room(Configured.Value, 40)];
        RecordingMove waiting = RecordingMove.Asked(RecordingId.New(), Shelf, Attic, 1_000, Now);
        moves.Hold(waiting);

        DiskBoard held = (await Board.ReadAsync(Cancel)).Board!;
        await moves.WithdrawAsync(waiting.RecordingId, Cancel);
        DiskBoard free = (await Board.ReadAsync(Cancel)).Board!;

        Assert.Equal(
            [
                (Configured.Value, null, true, DiskState.InUse, null),
                (Shelf.Value, "shelf-a", false, DiskState.Missing, DiskMoveState.WaitingForDisk),
                (Attic.Value, "attic-b", false, DiskState.Missing, null),
            ],
            held.Disks.Select(line => (line.Name?.Value, line.Folder, line.InUse, line.State, line.Move?.State)));
        Assert.Equal([Configured], free.Disks.Select(line => line.Name));
    }

    [Fact(DisplayName = "9.3: a disk that is away and switched off stays on the board as missing while recordings could not be moved off it, the next recording goes where it went without it, and the disk goes once the failures are forgotten")]
    public async Task ADiskSwitchedOffAndAwayStaysWhileAFailureLeavesIt()
    {
        disks.Hold(
            RecordingDiskShelf.Row(Shelf.Value, "shelf-a", inUse: false),
            RecordingDiskShelf.Row(Attic.Value, "attic-b", inUse: false));
        driver.Roots = [DiskPlacing.Room(Configured.Value, 40)];
        moves.Hold(RecordingMove.Asked(RecordingId.New(), Shelf, Attic, 1_000, Now).Begun(Now).GivenUp(MoveProblems.Mismatch, Now));

        DiskBoard held = (await Board.ReadAsync(Cancel)).Board!;
        await moves.ForgetAsync(Shelf, RecordingMoveStep.Failed, Cancel);
        DiskBoard free = (await Board.ReadAsync(Cancel)).Board!;

        Assert.Equal(
            [
                (Configured.Value, null, true, DiskState.InUse, null),
                (Shelf.Value, "shelf-a", false, DiskState.Missing, DiskMoveState.Ended),
            ],
            held.Disks.Select(line => (line.Name?.Value, line.Folder, line.InUse, line.State, line.Move?.State)));
        Assert.Equal([Configured], free.Disks.Select(line => line.Name));
        Assert.Equal((null, Configured), (held.Fixed, held.Next));
        Assert.Equal((held.Fixed, held.Next), (free.Fixed, free.Next));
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

    private static async Task<IDisposable?> ArrangedAsync(RecordingMoveHarness harness, Recording moved, string scene)
    {
        if (scene.Contains("found target", StringComparison.Ordinal))
        {
            harness.TheDriverFinds(RecordingMoveHarness.Shelf, "shelf-a");
        }

        if (scene == "another copied")
        {
            harness.Asked(harness.Kept(RecordingMoveHarness.Attic), RecordingMoveHarness.Shelf);
            await harness.TickAsync();
        }

        harness.Asked(moved, RecordingMoveHarness.Shelf);
        await BroughtToItsStepAsync(harness, scene);

        if (scene.EndsWith("start near", StringComparison.Ordinal))
        {
            harness.Reservations.Holding(
                RecordingTickFixture.Due(1, harness.Now.AddMinutes(1), harness.Now.AddMinutes(31)));
        }

        if (scene.EndsWith("encoded", StringComparison.Ordinal))
        {
            harness.Encodes.UnderWay.Add(moved.Id);
        }

        if (scene == "another not concluded")
        {
            harness.OverAndUnweighed(RecordingMoveHarness.Bulk);
        }

        harness.Checks.IsRunning = scene.EndsWith("checked", StringComparison.Ordinal);
        WrittenOrAway(harness, scene);

        return scene.EndsWith("read", StringComparison.Ordinal)
            ? harness.Mounts.Reads.Begin(moved.Id, RecordingMoveHarness.Bulk)
            : null;
    }

    private static async Task BroughtToItsStepAsync(RecordingMoveHarness harness, string scene)
    {
        if (scene.StartsWith("target", StringComparison.Ordinal) && scene.Contains("back", StringComparison.Ordinal))
        {
            harness.Driver.Away.Add(RecordingMoveHarness.Shelf.Value);
            await harness.TickAsync();
            harness.Driver.Away.Clear();
            harness.Clock.Turn(scene.EndsWith("rested", StringComparison.Ordinal)
                ? RecordingMoveSettings.Default.RestAfterBeingPutBack
                : TimeSpan.FromSeconds(1));
        }

        if (scene.Contains("seen again", StringComparison.Ordinal))
        {
            harness.TheAppLosesSightOf(RecordingMoveHarness.Shelf);
            await harness.TickAsync();
            harness.TheAppSeesAgain(RecordingMoveHarness.Shelf);
            harness.Clock.Turn(scene.EndsWith("rested", StringComparison.Ordinal)
                ? RecordingMoveSettings.Default.RestAfterBeingPutBack
                : TimeSpan.FromSeconds(1));
        }

        if (scene.StartsWith("copied", StringComparison.Ordinal) || scene.StartsWith("switched", StringComparison.Ordinal))
        {
            await harness.TickAsync();
        }

        if (scene.StartsWith("switched", StringComparison.Ordinal))
        {
            harness.Driver.Places();
            await harness.TickAsync();
        }

        if (scene.Contains("old file kept", StringComparison.Ordinal))
        {
            await TheOldFileIsKeptAsync(harness, scene.EndsWith("until now", StringComparison.Ordinal));
        }

        if (scene.EndsWith("called off since", StringComparison.Ordinal))
        {
            harness.Reservations.Holding(RecordingTickFixture.Due(1, harness.Now.AddMinutes(1), harness.Now.AddMinutes(31)));
            harness.Reservations.DueOnlyOnce = true;
            await harness.TickAsync();
            harness.Clock.Turn(TimeSpan.FromSeconds(1));
        }
    }

    private static async Task TheOldFileIsKeptAsync(RecordingMoveHarness harness, bool untilNow)
    {
        harness.Driver.RefusingToErase = SessionRefusalTitles.FileLeftBehind;
        await harness.TickAsync();

        if (untilNow)
        {
            harness.Driver.RefusingToErase = SessionRefusalTitles.RecordingInProgress;
            await harness.TickAsync();
            harness.Driver.RefusingToErase = null;
        }
    }

    private static void WrittenOrAway(RecordingMoveHarness harness, string scene)
    {
        OutputRoot? written = scene switch
        {
            "source written" => RecordingMoveHarness.Bulk,
            "target written" or "copied and target written" => RecordingMoveHarness.Shelf,
            "third disk written" => RecordingMoveHarness.Attic,
            _ => null,
        };

        if (written is not null)
        {
            harness.BeingWritten(written);
        }

        if (scene.EndsWith("source away", StringComparison.Ordinal))
        {
            harness.Driver.Away.Add(RecordingMoveHarness.Bulk.Value);
        }

        if (scene.EndsWith("target away", StringComparison.Ordinal))
        {
            harness.Driver.Away.Add(RecordingMoveHarness.Shelf.Value);
        }

        if (scene.Contains("target out of sight", StringComparison.Ordinal))
        {
            harness.TheAppLosesSightOf(RecordingMoveHarness.Shelf);
        }

        if (scene is "copied and source away" or "copied and target away")
        {
            harness.Driver.Fails(SessionRefusalTitles.OutputUnavailable);
        }

        if (scene.EndsWith("unmeasured", StringComparison.Ordinal))
        {
            OutputRoot unmeasured = scene.EndsWith("source unmeasured", StringComparison.Ordinal)
                ? RecordingMoveHarness.Bulk
                : RecordingMoveHarness.Shelf;

            harness.Driver.Unmeasured.Add(unmeasured.Value);
        }
    }

    private static async Task<RecordingDiskBoard> BoardOfAsync(RecordingMoveHarness harness)
    {
        RecordingDriver measured = new()
        {
            StorageSays = await harness.Driver.GetStorageAsync(Cancel),
            DisksSay = await harness.Driver.GetDisksAsync(Cancel),
        };

        return new RecordingDiskBoard(
            new StorageMonitor(measured, harness.Clock, StorageMonitorSettings.Default),
            measured,
            DiskPlacing.ADriverThatChoosesDisks(),
            new HeldRecordingDisks(),
            harness.Moves,
            harness.Recordings,
            harness.Reservations,
            harness.Encodes,
            harness.Mounts,
            harness.Checks,
            harness.Memory,
            new DisksInSight(harness.Sight, harness.Mounted),
            harness.Mounted,
            ReservedDiskNames.None,
            RecordingTickFixture.Settings,
            RecordingMoveSettings.Default,
            harness.Clock);
    }

    private static StorageRootDto Found(OutputRoot name, string folder, long free)
        => new() { Name = name.Value, Folder = folder, FreeBytes = free, TotalBytes = 8 * Terabyte, Writable = true };

    private static StorageDiskDto Disk(string folder, long free, string? name = null)
        => new() { Folder = folder, FreeBytes = free, TotalBytes = 8 * Terabyte, Name = name };
}
