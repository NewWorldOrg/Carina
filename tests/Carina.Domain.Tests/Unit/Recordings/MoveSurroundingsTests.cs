using Carina.Domain.Recordings;

using Puppis.Contracts;

namespace Carina.Domain.Tests.Unit.Recordings;

[Trait("Category", "Unit")]
public sealed class MoveSurroundingsTests
{
    private static readonly DateTime Noon = new(2026, 9, 2, 12, 0, 0, DateTimeKind.Utc);

    private static readonly OutputRoot Shelf = new("shelf-a-0a1b2c3d");

    private static readonly OutputRoot Attic = new("attic-b-11223344");

    private static readonly OutputRoot Third = new("primary");

    private static readonly RecordingId Recording = RecordingId.New();

    private static readonly MoveSurroundings Everything = new(true, Of(Shelf))
    {
        NotYetConcluded = new HashSet<RecordingId> { Recording },
        CheckIsRunning = true,
        ACopyIsUnderWay = true,
        Away = Of(Attic),
        OutOfSight = Of(Shelf, Attic),
    };

    [Theory(DisplayName = "7.4: of the things that hold a waiting row, the one that is told is the one that takes the most to end: a disk that is away, then a programme being recorded, then the recording being used, then a start close by, then a ledger check, then another copy")]
    [InlineData(0, MoveHold.Disk)]
    [InlineData(1, MoveHold.Recording)]
    [InlineData(2, MoveHold.Use)]
    [InlineData(3, MoveHold.ComingStart)]
    [InlineData(4, MoveHold.LedgerCheck)]
    [InlineData(5, MoveHold.AnotherMove)]
    [InlineData(6, null)]
    public void TheHoldThatTakesTheMostToEndIsTold(int ended, MoveHold? told)
    {
        MoveSurroundings left = Everything with { NotYetConcluded = new HashSet<RecordingId>() };
        left = ended > 0 ? left with { Away = Of(), OutOfSight = Of() } : left;
        left = ended > 1 ? left with { WrittenTo = Of() } : left;
        left = ended > 3 ? left with { StartIsNear = false } : left;
        left = ended > 4 ? left with { CheckIsRunning = false } : left;
        left = ended > 5 ? left with { ACopyIsUnderWay = false } : left;

        Assert.Equal(told, left.HoldOn(Row(RecordingMoveStep.Waiting), isUsed: ended < 3));
    }

    [Theory(DisplayName = "7.4: a copy under way goes no further for a programme being recorded, for a start close by and for a disk the driver no longer lists, and goes on through a use of the recording and a ledger check")]
    [InlineData(MoveHold.Disk, MoveHold.Disk)]
    [InlineData(MoveHold.Recording, MoveHold.Recording)]
    [InlineData(MoveHold.ComingStart, MoveHold.ComingStart)]
    [InlineData(MoveHold.Use, null)]
    [InlineData(MoveHold.LedgerCheck, null)]
    [InlineData(MoveHold.AnotherMove, null)]
    public void ACopyUnderWayIsHeldByLess(MoveHold around, MoveHold? told)
        => Assert.Equal(told, Only(around).HoldOn(Row(RecordingMoveStep.Copying), around is MoveHold.Use));

    [Theory(DisplayName = "9.3: a disk the driver lists without having measured it in time holds a move that waits or has its old file left, and not a copy under way, which the driver goes on with")]
    [InlineData(RecordingMoveStep.Waiting, MoveHold.Disk)]
    [InlineData(RecordingMoveStep.Copying, null)]
    [InlineData(RecordingMoveStep.Switched, MoveHold.Disk)]
    public void ADiskNotMeasuredInTimeHoldsNoCopyUnderWay(RecordingMoveStep step, MoveHold? told)
    {
        MoveSurroundings slow = MoveSurroundings.Clear with { Away = Of(Attic) };

        Assert.Equal(told, slow.HoldOn(Row(step), isUsed: false));
    }

    [Theory(DisplayName = "7.4: the file left behind is kept by a use of the recording, by a ledger check and by a disk that is away, and by no recording or start")]
    [InlineData(MoveHold.Disk, MoveHold.Disk)]
    [InlineData(MoveHold.Use, MoveHold.Use)]
    [InlineData(MoveHold.LedgerCheck, MoveHold.LedgerCheck)]
    [InlineData(MoveHold.Recording, null)]
    [InlineData(MoveHold.ComingStart, null)]
    [InlineData(MoveHold.AnotherMove, null)]
    public void TheFileLeftBehindIsHeldByWhatMayReadIt(MoveHold around, MoveHold? told)
        => Assert.Equal(told, Only(around).HoldOn(Row(RecordingMoveStep.Switched), around is MoveHold.Use));

    [Theory(DisplayName = "7.4: a recording and a disk that is away hold a row when it is either of its two disks, and no row of other disks")]
    [InlineData("shelf-a-0a1b2c3d", true)]
    [InlineData("attic-b-11223344", true)]
    [InlineData("primary", false)]
    public void EitherDiskHoldsTheRow(string disk, bool held)
    {
        RecordingMove row = Row(RecordingMoveStep.Waiting);
        MoveSurroundings written = new(false, Of(new OutputRoot(disk)));
        MoveSurroundings away = MoveSurroundings.Clear with { Away = Of(new OutputRoot(disk)) };

        Assert.Equal(held ? MoveHold.Recording : null, written.HoldOn(row, isUsed: false));
        Assert.Equal(held ? MoveHold.Disk : null, away.HoldOn(row, isUsed: false));
    }

    [Theory(DisplayName = "7.4: an encode or a conclusion that itself waits for a disk this process does not see makes the move wait for that disk, which is the one the recording is read from")]
    [InlineData(RecordingMoveStep.Waiting, "shelf-a-0a1b2c3d", MoveHold.Disk)]
    [InlineData(RecordingMoveStep.Waiting, "primary", MoveHold.Use)]
    [InlineData(RecordingMoveStep.Switched, "attic-b-11223344", MoveHold.Disk)]
    [InlineData(RecordingMoveStep.Switched, "shelf-a-0a1b2c3d", MoveHold.Use)]
    public void AUseThatWaitsForADiskIsAWaitForTheDisk(RecordingMoveStep step, string unseen, MoveHold told)
        => Assert.Equal(
            told,
            (MoveSurroundings.Clear with { OutOfSight = Of(new OutputRoot(unseen)) }).HoldOn(Row(step), isUsed: true));

    [Fact(DisplayName = "7.4: a recording that is over and not concluded yet is not moved, as a recording still, and for the disk while this process does not see it")]
    public void ARecordingNotConcludedHoldsItsOwnRow()
    {
        MoveSurroundings around = MoveSurroundings.Clear with { NotYetConcluded = new HashSet<RecordingId> { Recording } };

        Assert.Equal(MoveHold.Recording, around.HoldOn(Row(RecordingMoveStep.Waiting), isUsed: false));
        Assert.Equal(MoveHold.Disk, (around with { OutOfSight = Of(Shelf) }).HoldOn(Row(RecordingMoveStep.Waiting), isUsed: false));
        Assert.Null((around with { NotYetConcluded = new HashSet<RecordingId> { RecordingId.New() } })
            .HoldOn(Row(RecordingMoveStep.Waiting), isUsed: false));
    }

    [Theory(DisplayName = "7.4, 9.3: a move that waits to go to a disk this process does not see waits for that disk, since the recording could not be played from there; one that leaves such a disk, and a copy under way or in place, go on, since the driver does the copying")]
    [InlineData(RecordingMoveStep.Waiting, "attic-b-11223344", MoveHold.Disk)]
    [InlineData(RecordingMoveStep.Waiting, "shelf-a-0a1b2c3d", null)]
    [InlineData(RecordingMoveStep.Waiting, "primary", null)]
    [InlineData(RecordingMoveStep.Copying, "attic-b-11223344", null)]
    [InlineData(RecordingMoveStep.Copying, "shelf-a-0a1b2c3d", null)]
    [InlineData(RecordingMoveStep.Switched, "attic-b-11223344", null)]
    [InlineData(RecordingMoveStep.Switched, "shelf-a-0a1b2c3d", null)]
    public void OnlyAWaitingMoveWaitsForItsTargetToBeSeen(RecordingMoveStep step, string unseen, MoveHold? told)
        => Assert.Equal(
            told,
            (MoveSurroundings.Clear with { OutOfSight = Of(new OutputRoot(unseen)) }).HoldOn(Row(step), isUsed: false));

    [Fact(DisplayName = "7.4: a target this process does not see is told before everything else that holds a waiting move")]
    public void ATargetOutOfSightIsToldFirst()
        => Assert.Equal(
            MoveHold.Disk,
            (Everything with { Away = Of(), OutOfSight = Of(Attic) }).HoldOn(Row(RecordingMoveStep.Waiting), isUsed: true));

    [Fact(DisplayName = "a disk is there when the driver measures it, and away when the driver leaves it out or has not measured it")]
    public void ADiskIsThereWhenTheDriverMeasuresIt()
    {
        StorageRootDto[] measured =
        [
            new StorageRootDto { Name = Shelf.Value, TotalBytes = 100 },
            new StorageRootDto { Name = Attic.Value, TotalBytes = 0 },
        ];

        Assert.Equal(
            [true, false, false],
            new[] { Shelf, Attic, Third }.Select(disk => MoveSurroundings.IsThere(measured, disk)));
    }

    private static MoveSurroundings Only(MoveHold hold)
        => new(hold is MoveHold.ComingStart, hold is MoveHold.Recording ? Of(Shelf) : Of())
        {
            CheckIsRunning = hold is MoveHold.LedgerCheck,
            ACopyIsUnderWay = hold is MoveHold.AnotherMove,
            Away = hold is MoveHold.Disk ? Of(Attic) : Of(),
            Unlisted = hold is MoveHold.Disk ? Of(Attic) : Of(),
        };

    private static RecordingMove Row(RecordingMoveStep step)
        => RecordingMove.Rehydrate(Recording, Shelf, Attic, step, null, 1_000, Noon, Noon);

    private static HashSet<OutputRoot> Of(params OutputRoot[] disks) => [.. disks];
}
