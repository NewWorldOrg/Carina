using Carina.Domain.Recordings;
using Carina.Infrastructure.Recordings;
using Carina.Infrastructure.Tests.Fixtures.Recordings;

using Microsoft.EntityFrameworkCore;

using Puppis.Contracts;

using static Carina.Infrastructure.Tests.Fixtures.Recordings.RecordingMoveHarness;

namespace Carina.Infrastructure.Tests.Unit.Infra.Recordings;

[Trait("Category", "Unit")]
public sealed class RecordingMoveRoundTests
{
    private static readonly TimeSpan PastTheRest = RecordingMoveSettings.Default.RestAfterBeingPutBack + TimeSpan.FromSeconds(1);

    private readonly RecordingMoveHarness moving = new();

    [Fact(DisplayName = "7.2: a recording asked for is copied, its row is switched with the recording's, the file it left is removed and the row is done, one step a round")]
    public async Task ARecordingIsCopiedSwitchedAndItsSourceRemoved()
    {
        Recording recording = moving.Kept(Bulk);
        moving.Asked(recording, Shelf);

        RecordingMoveRun begun = await moving.TickAsync();

        Assert.Equal(RecordingMoveStep.Copying, moving.Row(recording).Step);
        Assert.Equal(
            [(recording.Id.Wire, Bulk.Value, Shelf.Value)],
            moving.Driver.Copies.Select(asked => (asked.RecordingId, asked.From, asked.To)));
        Assert.Equal(1, begun.Begun);

        RecordingMoveRun underWay = await moving.TickAsync();

        Assert.Equal(RecordingMoveStep.Copying, moving.Row(recording).Step);
        Assert.Equal(Bulk, recording.OutputRoot);
        Assert.False(underWay.ChangedSomething);

        moving.Driver.Places();
        RecordingMoveRun switched = await moving.TickAsync();

        Assert.Equal(RecordingMoveStep.Switched, moving.Row(recording).Step);
        Assert.Equal(Shelf, recording.OutputRoot);
        Assert.Equal(Shelf, moving.Mounts.Reads.Now(recording.Id, Bulk));
        Assert.True(moving.Driver.Has(Bulk, recording.Id));
        Assert.Equal(1, switched.Switched);

        RecordingMoveRun finished = await moving.TickAsync();

        Assert.Equal(RecordingMoveStep.Done, moving.Row(recording).Step);
        Assert.False(moving.Driver.Has(Bulk, recording.Id));
        Assert.True(moving.Driver.Has(Shelf, recording.Id));
        Assert.Equal(1, finished.Finished);
        Assert.Single(moving.Driver.Begun);
    }

    [Fact(DisplayName = "7.1: one recording is copied at a time, in the order asked, and the next begins once the one before is switched")]
    public async Task OneRecordingIsCopiedAtATime()
    {
        Recording first = moving.Kept(Bulk);
        Recording second = moving.Kept(Bulk);
        moving.Asked(first, Shelf);
        moving.Asked(second, Shelf);

        await moving.TickAsync();
        await moving.TickAsync();

        Assert.Equal(
            (RecordingMoveStep.Copying, RecordingMoveStep.Waiting),
            (moving.Row(first).Step, moving.Row(second).Step));
        Assert.Single(moving.Driver.Copies);

        moving.Driver.Places();
        await moving.TickAsync();

        Assert.Equal(
            (RecordingMoveStep.Switched, RecordingMoveStep.Copying),
            (moving.Row(first).Step, moving.Row(second).Step));
        Assert.Equal([first.Id.Wire, second.Id.Wire], moving.Driver.Copies.Select(asked => asked.RecordingId));
    }

    [Fact(DisplayName = "7.2: the done rows of a disk stay while other recordings of it are still being moved, and go once none is")]
    public async Task TheDoneRowsOfADiskGoOnceNothingOfItIsBeingMoved()
    {
        Recording first = moving.Kept(Bulk);
        Recording second = moving.Kept(Bulk);
        moving.Asked(first, Shelf);
        moving.Asked(second, Shelf);
        await moving.TickAsync();
        moving.Driver.Places();
        await moving.TickAsync();
        await moving.TickAsync();

        Assert.Equal(
            (RecordingMoveStep.Done, RecordingMoveStep.Copying),
            (moving.Row(first).Step, moving.Row(second).Step));

        moving.Driver.Places();
        await moving.TickAsync();
        await moving.TickAsync();
        await moving.TickAsync();

        Assert.Empty(moving.Moves.Rows);
        Assert.Equal((Shelf, Shelf), (first.OutputRoot, second.OutputRoot));
    }

    [Fact(DisplayName = "7.3 row 1 (waiting, nothing copied): after a stop before any copy, the round begins at step 1")]
    public async Task AWaitingRowBeginsAtTheFirstStepAfterAStop()
    {
        Recording recording = moving.Kept(Bulk);
        moving.Asked(recording, Shelf);
        moving.TheAppStartsAgain();
        moving.Driver.StartsAgain();

        await moving.TickAsync();

        Assert.Equal(RecordingMoveStep.Copying, moving.Row(recording).Step);
        Assert.Single(moving.Driver.Copies);
    }

    [Fact(DisplayName = "7.3 row 2 (copying, copy cut short): the app that stopped right after writing copying sends the asking, and one that stopped after sending it sends the same asking again and only hears how far the copy is")]
    public async Task ACopyingRowIsAskedForAgainAfterTheAppStopped()
    {
        Recording recording = moving.Kept(Bulk);
        moving.Moves.Hold(moving.Asked(recording, Shelf).Begun(moving.Now));

        await moving.TickAsync();

        Assert.Single(moving.Driver.Copies);

        moving.TheAppStartsAgain();
        await moving.TickAsync();

        Assert.Equal(2, moving.Driver.Begun.Count);
        Assert.Single(moving.Driver.Copies);
        Assert.Equal(RecordingMoveStep.Copying, moving.Row(recording).Step);
    }

    [Fact(DisplayName = "7.3 row 2 (copying, copy cut short): a driver that started again has forgotten the copy, so the same asking is sent again and it copies from the head")]
    public async Task ACopyTheDriverForgotIsCopiedFromTheHead()
    {
        Recording recording = moving.Kept(Bulk);
        moving.Asked(recording, Shelf);
        await moving.TickAsync();
        moving.Driver.StartsAgain();

        await moving.TickAsync();

        Assert.Equal(2, moving.Driver.Copies.Count);
        Assert.Equal(RecordingMoveStep.Copying, moving.Row(recording).Step);
    }

    [Fact(DisplayName = "7.3 row 3 (copying, both files there): an app that stopped before the switch asks again, hears placed without a second copy, and switches")]
    public async Task APlacedCopyIsSwitchedAfterTheAppStopped()
    {
        Recording recording = moving.Kept(Bulk);
        moving.Asked(recording, Shelf);
        await moving.TickAsync();
        moving.Driver.Places();
        moving.TheAppStartsAgain();

        await moving.TickAsync();

        Assert.Equal(RecordingMoveStep.Switched, moving.Row(recording).Step);
        Assert.Equal(Shelf, recording.OutputRoot);
        Assert.Single(moving.Driver.Copies);
    }

    [Fact(DisplayName = "7.3 row 3 as built: a driver that started again answers verifying when both files are the same size, and the row waits as a copy under way until it is placed")]
    public async Task ADriverThatStartedAgainVerifiesBeforeItSaysPlaced()
    {
        Recording recording = moving.Kept(Bulk);
        moving.Asked(recording, Shelf);
        await moving.TickAsync();
        moving.Driver.Places();
        moving.TheAppStartsAgain();
        moving.Driver.StartsAgain();

        await moving.TickAsync();

        Assert.Equal(MoveStates.Verifying, moving.Driver.Last?.State);
        Assert.Equal(RecordingMoveStep.Copying, moving.Row(recording).Step);
        Assert.Equal(Bulk, recording.OutputRoot);

        moving.Driver.Places();
        await moving.TickAsync();

        Assert.Equal(RecordingMoveStep.Switched, moving.Row(recording).Step);
        Assert.Single(moving.Driver.Copies);
    }

    [Fact(DisplayName = "7.3 row 3 (copying, another file at the target): the driver touches nothing, the row fails with targetHoldsAnotherFile and both files stay")]
    public async Task AnotherFileAtTheTargetFailsTheRow()
    {
        Recording recording = moving.Kept(Bulk);
        moving.Driver.Holds(Shelf, recording.Id, Size + 1);
        moving.Asked(recording, Shelf);

        await moving.TickAsync();

        Assert.Equal(MoveProblems.TargetHoldsAnotherFile, moving.Row(recording).WhyItFailed);
        Assert.Equal(Bulk, recording.OutputRoot);
        Assert.True(moving.Driver.Has(Bulk, recording.Id));
        Assert.True(moving.Driver.Has(Shelf, recording.Id));
    }

    [Theory(DisplayName = "7.3 row 4 (copying, a disk gone): whether the driver says the disk is unknown or unavailable, the row goes back to waiting and is copied once the disk is back")]
    [InlineData(SessionRefusalTitles.OutputUnavailable)]
    [InlineData(SessionRefusalTitles.UnknownOutputRoot)]
    public async Task ARowWhoseDiskIsAwayWaitsForIt(string said)
    {
        Recording recording = moving.Kept(Bulk);
        moving.Asked(recording, Shelf);
        moving.Driver.Away.Add(Shelf.Value);
        moving.Driver.AwayAnswer = said;

        RecordingMoveRun run = await moving.TickAsync();

        Assert.Equal(RecordingMoveStep.Waiting, moving.Row(recording).Step);
        Assert.Equal(1, run.PutBack);
        Assert.Empty(moving.Driver.Copies);

        moving.Driver.Away.Clear();
        moving.Clock.Turn(PastTheRest);
        await moving.TickAsync();

        Assert.Equal(RecordingMoveStep.Copying, moving.Row(recording).Step);
        Assert.Single(moving.Driver.Copies);
    }

    [Fact(DisplayName = "7.3 row 4 (copying, a disk gone): a copy the driver ended because the disk went away puts the row back to waiting, and it is copied from the head later")]
    public async Task ACopyEndedByADiskGoingAwayIsPutBack()
    {
        Recording recording = moving.Kept(Bulk);
        moving.Asked(recording, Shelf);
        await moving.TickAsync();
        moving.Driver.Fails(SessionRefusalTitles.OutputUnavailable);

        await moving.TickAsync();

        Assert.Equal(RecordingMoveStep.Waiting, moving.Row(recording).Step);

        moving.Clock.Turn(PastTheRest);
        await moving.TickAsync();

        Assert.Equal(2, moving.Driver.Copies.Count);
    }

    [Fact(DisplayName = "7.3 row 4: while a row put back rests, the recording asked after it is copied, so one disk being away holds up nothing else")]
    public async Task ARowPutBackDoesNotHoldUpTheOthers()
    {
        Recording toTheShelf = moving.Kept(Bulk);
        Recording toTheAttic = moving.Kept(Bulk);
        moving.Asked(toTheShelf, Shelf);
        moving.Moves.Hold(RecordingMove.Asked(toTheAttic.Id, Bulk, Attic, Size, moving.Now.AddSeconds(5)));
        moving.Driver.Away.Add(Shelf.Value);

        await moving.TickAsync();
        await moving.TickAsync();

        Assert.Equal(
            (RecordingMoveStep.Waiting, RecordingMoveStep.Copying),
            (moving.Row(toTheShelf).Step, moving.Row(toTheAttic).Step));
    }

    [Fact(DisplayName = "7.3 row 5 (switched, both files there): an app that stopped before the source was removed asks for the removal again")]
    public async Task ASwitchedRowHasItsSourceRemovedAfterTheAppStopped()
    {
        Recording recording = moving.Kept(Bulk);
        await moving.SwitchedAsync(recording, Shelf);
        moving.TheAppStartsAgain();
        moving.Driver.StartsAgain();

        await moving.TickAsync();

        Assert.Equal(RecordingMoveStep.Done, moving.Row(recording).Step);
        Assert.False(moving.Driver.Has(Bulk, recording.Id));
    }

    [Fact(DisplayName = "7.3 row 5 (switched, source could not be removed): the row stays switched and the removal is asked for again the next round")]
    public async Task ASourceThatCouldNotBeRemovedIsAskedForAgain()
    {
        Recording recording = moving.Kept(Bulk);
        await moving.SwitchedAsync(recording, Shelf);
        moving.Driver.RefusingToErase = SessionRefusalTitles.FileLeftBehind;

        await moving.TickAsync();

        Assert.Equal(RecordingMoveStep.Switched, moving.Row(recording).Step);

        moving.Driver.RefusingToErase = null;
        await moving.TickAsync();

        Assert.Equal(RecordingMoveStep.Done, moving.Row(recording).Step);
        Assert.Equal(2, moving.Driver.ErasuresAsked.Count);
    }

    [Fact(DisplayName = "7.3 row 6 (switched, source already gone): the driver says nothing was there to remove, and the row is done")]
    public async Task ASourceAlreadyGoneMakesTheRowDone()
    {
        Recording recording = moving.Kept(Bulk);
        await moving.SwitchedAsync(recording, Shelf);
        moving.Driver.Loses(Bulk, recording.Id);

        await moving.TickAsync();

        Assert.Equal(RecordingMoveStep.Done, moving.Row(recording).Step);
        Assert.Equal(Shelf, recording.OutputRoot);
    }

    [Fact(DisplayName = "7.3 row 7 (switched, source disk gone): the row waits for the disk with the recording read from its new disk, and a stop asked meanwhile takes the row away without waiting")]
    public async Task ASourceDiskGoneIsWaitedForUntilAStopIsAsked()
    {
        Recording recording = moving.Kept(Bulk);
        await moving.SwitchedAsync(recording, Shelf);
        moving.Driver.Away.Add(Bulk.Value);

        await moving.TickAsync();

        Assert.Equal(RecordingMoveStep.Switched, moving.Row(recording).Step);
        Assert.Equal(Shelf, recording.OutputRoot);

        await moving.Service.StopAsync(Bulk, CancellationToken.None);
        RecordingMoveRun run = await moving.TickAsync();

        Assert.Null(moving.RowOrNone(recording));
        Assert.Equal(Shelf, recording.OutputRoot);
        Assert.Equal(1, run.Removed);
    }

    [Fact(DisplayName = "7.3 row 8 (switched, target disk gone): the row waits for the disk, and a stop asked meanwhile puts the recording back on the disk it left and takes the row away")]
    public async Task ATargetDiskGoneIsWaitedForUntilAStopPutsTheRecordingBack()
    {
        Recording recording = moving.Kept(Bulk);
        await moving.SwitchedAsync(recording, Shelf);
        moving.Driver.Away.Add(Shelf.Value);

        await moving.TickAsync();

        Assert.Equal(RecordingMoveStep.Switched, moving.Row(recording).Step);
        Assert.Equal(Shelf, recording.OutputRoot);

        await moving.Service.StopAsync(Bulk, CancellationToken.None);
        await moving.TickAsync();

        Assert.Null(moving.RowOrNone(recording));
        Assert.Equal(Bulk, recording.OutputRoot);
        Assert.Equal(Bulk, moving.Mounts.Reads.Now(recording.Id, Shelf));
        Assert.True(moving.Driver.Has(Bulk, recording.Id));
    }

    [Fact(DisplayName = "7.3 rows 7 and 8: with both disks gone, or the driver not saying which is there, a stop changes nothing yet")]
    public async Task AStopWithBothDisksGoneChangesNothingYet()
    {
        Recording recording = moving.Kept(Bulk);
        await moving.SwitchedAsync(recording, Shelf);
        moving.Driver.Away.Add(Bulk.Value);
        moving.Driver.Away.Add(Shelf.Value);
        await moving.Service.StopAsync(Bulk, CancellationToken.None);

        await moving.TickAsync();

        Assert.Equal(RecordingMoveStep.Switched, moving.Row(recording).Step);
        Assert.Equal(Shelf, recording.OutputRoot);
    }

    [Fact(DisplayName = "7.3 row 9 (switched, file at the target lost): the driver keeps the source and says targetNotInPlace, the recording is read from the disk it left again and the row fails")]
    public async Task AFileLostAtTheTargetPutsTheRecordingBack()
    {
        Recording recording = moving.Kept(Bulk);
        await moving.SwitchedAsync(recording, Shelf);
        moving.Driver.Loses(Shelf, recording.Id);

        RecordingMoveRun run = await moving.TickAsync();

        Assert.Equal(MoveProblems.TargetNotInPlace, moving.Row(recording).WhyItFailed);
        Assert.Equal(Bulk, recording.OutputRoot);
        Assert.Equal(Bulk, moving.Mounts.Reads.Now(recording.Id, Shelf));
        Assert.True(moving.Driver.Has(Bulk, recording.Id));
        Assert.Equal(1, run.Failed);
    }

    [Theory(DisplayName = "7.3: a combination the table does not have fails the row and removes nothing, whether it turns up at the copy or at the removal of the source")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ACombinationTheTableDoesNotHaveFailsTheRow(bool atTheCopy)
    {
        Recording recording = moving.Kept(Bulk);

        if (atTheCopy)
        {
            moving.Asked(recording, Shelf);
            moving.Driver.RefusingToBegin = SessionRefusalTitles.Rejected;
        }
        else
        {
            await moving.SwitchedAsync(recording, Shelf);
            moving.Driver.RefusingToErase = SessionRefusalTitles.Rejected;
        }

        await moving.TickAsync();

        Assert.Equal(SessionRefusalTitles.Rejected, moving.Row(recording).WhyItFailed);
        Assert.True(moving.Driver.Has(Bulk, recording.Id));
        Assert.Equal(atTheCopy ? Bulk : Shelf, recording.OutputRoot);
    }

    [Fact(DisplayName = "7.3 as built: a source that is no regular file fails the row with sourceMissing, and the recording stays where its row says")]
    public async Task ASourceThatIsNoFileFailsTheRow()
    {
        Recording recording = moving.Kept(Bulk);
        moving.Driver.Loses(Bulk, recording.Id);
        moving.Asked(recording, Shelf);

        await moving.TickAsync();

        Assert.Equal(MoveProblems.SourceMissing, moving.Row(recording).WhyItFailed);
        Assert.Equal(Bulk, recording.OutputRoot);
    }

    [Fact(DisplayName = "7.4: with a reservation starting within two minutes nothing is copied, a copy under way is stopped and its row put back, and it is copied from the head once the start is past")]
    public async Task NothingIsCopiedCloseToAStart()
    {
        Recording recording = moving.Kept(Bulk);
        moving.Asked(recording, Shelf);
        await moving.TickAsync();
        moving.Reservations.Holding(RecordingTickFixture.Due(1, from: moving.Now.AddMinutes(1), until: moving.Now.AddMinutes(31)));
        moving.Reservations.DueOnlyOnce = true;

        RecordingMoveRun run = await moving.TickAsync();

        Assert.Equal(RecordingMoveStep.Waiting, moving.Row(recording).Step);
        Assert.Equal(1, moving.Driver.Stops);
        Assert.Equal(MoveStates.Stopped, moving.Driver.Last?.State);
        Assert.Equal(1, run.PutBack);
        Assert.Equal(RecordingMoveSettings.Default.ClearOfAStart, Assert.Single(moving.Reservations.AskedAhead.Distinct()));
        Assert.Equal(TimeSpan.FromMinutes(2), RecordingMoveSettings.Default.ClearOfAStart);

        moving.Clock.Turn(PastTheRest);
        await moving.TickAsync();

        Assert.Equal(RecordingMoveStep.Copying, moving.Row(recording).Step);
        Assert.Equal(2, moving.Driver.Copies.Count);
    }

    [Fact(DisplayName = "7.4: while a start stays near, a row put back is not begun again, however long it has rested")]
    public async Task ARowPutBackIsNotBegunWhileAStartStaysNear()
    {
        Recording recording = moving.Kept(Bulk);
        moving.Asked(recording, Shelf);
        moving.Reservations.Holding(RecordingTickFixture.Due(1, from: moving.Now.AddMinutes(1), until: moving.Now.AddMinutes(31)));

        await moving.TickAsync();
        moving.Clock.Turn(PastTheRest);
        await moving.TickAsync();

        Assert.Equal(RecordingMoveStep.Waiting, moving.Row(recording).Step);
        Assert.Empty(moving.Driver.Begun);
        Assert.Equal(0, moving.Driver.Stops);
    }

    [Fact(DisplayName = "7.4: a reservation already being recorded is not a start to keep clear of, so only what is not yet started counts for the two minutes")]
    public async Task AReservationBeingRecordedIsNotAStartToKeepClearOf()
    {
        Recording recording = moving.Kept(Bulk);
        moving.Asked(recording, Shelf);
        moving.Reservations.Holding(RecordingTickFixture.Due(
            1,
            from: moving.Now.AddMinutes(-10),
            until: moving.Now.AddMinutes(20),
            startedAt: moving.Now.AddMinutes(-10)));

        await moving.TickAsync();

        Assert.Equal(RecordingMoveStep.Copying, moving.Row(recording).Step);
    }

    [Theory(DisplayName = "7.4: a programme being recorded on the disk a move leaves or goes to keeps it from being copied and stops its copy, and one on a third disk does neither")]
    [InlineData("bulk", true)]
    [InlineData("shelf-a-0a1b2c3d", true)]
    [InlineData("attic-b-11223344", false)]
    public async Task ARecordingOnEitherDiskOfAMoveHoldsIt(string recordedOn, bool held)
    {
        Recording recording = moving.Kept(Bulk);
        moving.Asked(recording, Shelf);
        await moving.TickAsync();
        Recording written = moving.BeingWritten(new OutputRoot(recordedOn));

        await moving.TickAsync();

        Assert.Equal(held ? RecordingMoveStep.Waiting : RecordingMoveStep.Copying, moving.Row(recording).Step);
        Assert.Equal(held ? 1 : 0, moving.Driver.Stops);

        moving.Clock.Turn(PastTheRest);
        await moving.TickAsync();

        Assert.Equal(held ? RecordingMoveStep.Waiting : RecordingMoveStep.Copying, moving.Row(recording).Step);
        Assert.Single(moving.Driver.Copies);
        Assert.True(written.IsInFlight);
    }

    [Fact(DisplayName = "7.4: a copy already placed when the round would stop it for a recording is switched, so a checked copy is never thrown away")]
    public async Task ACopyPlacedWhenItWouldBeStoppedIsSwitched()
    {
        Recording recording = moving.Kept(Bulk);
        moving.Asked(recording, Shelf);
        await moving.TickAsync();
        moving.Driver.Places();
        moving.BeingWritten(Shelf);

        await moving.TickAsync();

        Assert.Equal(RecordingMoveStep.Switched, moving.Row(recording).Step);
        Assert.Equal(Shelf, recording.OutputRoot);
    }

    [Theory(DisplayName = "7.4: a recording still being written, one with an encode under way and one being read are passed over, the next is moved first, and they are tried again later")]
    [InlineData("written")]
    [InlineData("encoded")]
    [InlineData("read")]
    public async Task ARecordingThatCannotBeCopiedNowIsPassedOver(string because)
    {
        Recording busy = because == "written" ? moving.BeingWritten(Attic) : moving.Kept(Attic);
        Recording free = moving.Kept(Bulk);
        moving.Asked(busy, Shelf);
        moving.Asked(free, Attic);
        using IDisposable? reading = because == "read" ? moving.Mounts.Reads.Begin(busy.Id, Attic) : null;

        if (because == "encoded")
        {
            moving.Encodes.UnderWay.Add(busy.Id);
        }

        if (because == "written")
        {
            moving.Moves.Hold(RecordingMove.Asked(free.Id, Bulk, new OutputRoot("cellar-c-55667788"), Size, moving.Now.AddSeconds(9)));
            moving.Driver.Disks.Add("cellar-c-55667788");
        }

        await moving.TickAsync();

        Assert.Equal(
            (RecordingMoveStep.Waiting, RecordingMoveStep.Copying),
            (moving.Row(busy).Step, moving.Row(free).Step));
        Assert.Equal([free.Id.Wire], moving.Driver.Copies.Select(asked => asked.RecordingId));
    }

    [Fact(DisplayName = "7.4: a recording passed over for an encode or a read is moved once that has ended")]
    public async Task ARecordingPassedOverIsMovedOnceItIsFree()
    {
        Recording recording = moving.Kept(Bulk);
        moving.Asked(recording, Shelf);
        moving.Encodes.UnderWay.Add(recording.Id);
        RecordingRead reading = moving.Mounts.Reads.Begin(recording.Id, Bulk);

        await moving.TickAsync();
        moving.Encodes.UnderWay.Clear();
        await moving.TickAsync();

        Assert.Equal(RecordingMoveStep.Waiting, moving.Row(recording).Step);

        reading.Dispose();
        await moving.TickAsync();

        Assert.Equal(RecordingMoveStep.Copying, moving.Row(recording).Step);
    }

    [Theory(DisplayName = "7.4: the file a recording left is not removed while an encode of it is under way, while it is being read or while a ledger check runs, and is removed once that is over")]
    [InlineData("encoded")]
    [InlineData("read")]
    [InlineData("checked")]
    public async Task TheSourceIsNotRemovedWhileItMayStillBeRead(string because)
    {
        Recording recording = moving.Kept(Bulk);
        await moving.SwitchedAsync(recording, Shelf);
        using RecordingRead? reading = because == "read" ? moving.Mounts.Reads.Begin(recording.Id, Bulk) : null;
        moving.Checks.IsRunning = because == "checked";

        if (because == "encoded")
        {
            moving.Encodes.UnderWay.Add(recording.Id);
        }

        await moving.TickAsync();

        Assert.Equal(RecordingMoveStep.Switched, moving.Row(recording).Step);
        Assert.Empty(moving.Driver.ErasuresAsked);
        Assert.Equal(Shelf, reading?.Root ?? Shelf);

        reading?.Dispose();
        moving.Checks.IsRunning = false;
        moving.Encodes.UnderWay.Clear();
        await moving.TickAsync();

        Assert.Equal(RecordingMoveStep.Done, moving.Row(recording).Step);
    }

    [Fact(DisplayName = "7.4: while a ledger check runs no copy is begun, a copy already under way goes on, and copying begins once the check is over")]
    public async Task NoCopyIsBegunWhileALedgerCheckRuns()
    {
        Recording first = moving.Kept(Bulk);
        Recording second = moving.Kept(Bulk);
        moving.Asked(first, Shelf);
        moving.Checks.IsRunning = true;

        await moving.TickAsync();

        Assert.Equal(RecordingMoveStep.Waiting, moving.Row(first).Step);
        Assert.Empty(moving.Driver.Begun);

        moving.Checks.IsRunning = false;
        await moving.TickAsync();
        moving.Asked(second, Shelf);
        moving.Checks.IsRunning = true;
        await moving.TickAsync();

        Assert.Equal(
            (RecordingMoveStep.Copying, RecordingMoveStep.Waiting),
            (moving.Row(first).Step, moving.Row(second).Step));
        Assert.Equal(0, moving.Driver.Stops);
    }

    [Fact(DisplayName = "7.4: a copy that ran out of room fails its row and every row still waiting for the same disk with noRoomLeft, and leaves a row waiting for another disk")]
    public async Task RunningOutOfRoomFailsTheRowsWaitingForThatDisk()
    {
        Recording copied = moving.Kept(Bulk);
        Recording alsoForTheShelf = moving.Kept(Bulk);
        Recording forTheAttic = moving.Kept(Shelf);
        moving.Asked(copied, Shelf);
        moving.Asked(alsoForTheShelf, Shelf);
        moving.Moves.Hold(RecordingMove.Asked(forTheAttic.Id, Shelf, Attic, Size, moving.Now.AddSeconds(30)));
        moving.BeingWritten(Attic);
        await moving.TickAsync();
        moving.Driver.Fails(MoveProblems.NoRoomLeft);

        RecordingMoveRun run = await moving.TickAsync();

        Assert.Equal(
            (MoveProblems.NoRoomLeft, MoveProblems.NoRoomLeft, RecordingMoveStep.Waiting),
            (moving.Row(copied).WhyItFailed, moving.Row(alsoForTheShelf).WhyItFailed, moving.Row(forTheAttic).Step));
        Assert.Equal(2, run.Failed);
        Assert.Equal((Bulk, Bulk), (copied.OutputRoot, alsoForTheShelf.OutputRoot));
    }

    [Theory(DisplayName = "as built: a copy that ended with copyFailed or mismatch is final, so its row fails and is never asked for again")]
    [InlineData(MoveProblems.CopyFailed)]
    [InlineData(MoveProblems.Mismatch)]
    public async Task ACopyThatFailedIsFinal(string problem)
    {
        Recording recording = moving.Kept(Bulk);
        moving.Asked(recording, Shelf);
        await moving.TickAsync();
        moving.Driver.Fails(problem);

        await moving.TickAsync();
        moving.Clock.Turn(PastTheRest);
        await moving.TickAsync();
        await moving.TickAsync();

        Assert.Equal(problem, moving.Row(recording).WhyItFailed);
        Assert.Single(moving.Driver.Begun);
        Assert.Equal(Bulk, recording.OutputRoot);
    }

    [Fact(DisplayName = "as built: moveUnderWay can be said with no copy running, so the row goes back to waiting and is asked for again later instead of failing")]
    public async Task MoveUnderWayPutsTheRowBackToWait()
    {
        Recording recording = moving.Kept(Bulk);
        moving.Asked(recording, Shelf);
        moving.Driver.RefusingToBegin = MoveProblems.MoveUnderWay;

        await moving.TickAsync();

        Assert.Equal(RecordingMoveStep.Waiting, moving.Row(recording).Step);

        moving.Driver.RefusingToBegin = null;
        moving.Clock.Turn(PastTheRest);
        await moving.TickAsync();

        Assert.Equal(RecordingMoveStep.Copying, moving.Row(recording).Step);
    }

    [Fact(DisplayName = "7.4 stop: the copy under way is stopped and its row taken away, the waiting rows are gone already, and the recording stays on the disk it is on")]
    public async Task AStopTakesTheCopyingRowAway()
    {
        Recording copied = moving.Kept(Bulk);
        Recording waiting = moving.Kept(Bulk);
        moving.Asked(copied, Shelf);
        moving.Asked(waiting, Shelf);
        await moving.TickAsync();
        await moving.Service.StopAsync(Bulk, CancellationToken.None);

        RecordingMoveRun run = await moving.TickAsync();

        Assert.Empty(moving.Moves.Rows);
        Assert.Equal(1, moving.Driver.Stops);
        Assert.Equal(MoveStates.Stopped, moving.Driver.Last?.State);
        Assert.Equal((Bulk, Bulk), (copied.OutputRoot, waiting.OutputRoot));
        Assert.Equal(1, run.Removed);
    }

    [Fact(DisplayName = "7.4 stop: when the driver answers the stop with placed, the row is not taken away, and that one recording is moved to the end")]
    public async Task AStopAnsweredWithPlacedFinishesThatOneRecording()
    {
        Recording recording = moving.Kept(Bulk);
        moving.Asked(recording, Shelf);
        await moving.TickAsync();
        moving.Driver.Places();
        await moving.Service.StopAsync(Bulk, CancellationToken.None);

        await moving.TickAsync();

        Assert.Equal(RecordingMoveStep.Switched, moving.Row(recording).Step);
        Assert.Equal(Shelf, recording.OutputRoot);

        await moving.TickAsync();

        Assert.Equal(RecordingMoveStep.Done, moving.Row(recording).Step);
        Assert.False(moving.Driver.Has(Bulk, recording.Id));
    }

    [Fact(DisplayName = "as built: a stop the driver answers with 503 stays in force, so the row is kept until a later answer says the copy has stopped")]
    public async Task AStopAnsweredLateKeepsTheRowUntilTheCopyHasStopped()
    {
        Recording recording = moving.Kept(Bulk);
        moving.Asked(recording, Shelf);
        await moving.TickAsync();
        moving.Driver.StopAnswersLate = true;
        await moving.Service.StopAsync(Bulk, CancellationToken.None);

        await moving.TickAsync();

        Assert.Equal(RecordingMoveStep.Copying, moving.Row(recording).Step);

        await moving.TickAsync();

        Assert.Empty(moving.Moves.Rows);
        Assert.Equal(2, moving.Driver.Stops);
    }

    [Fact(DisplayName = "7.4 stop: a stop asked of a row the app had not yet sent to the driver, after the app stopped, takes the row away and begins no copy")]
    public async Task AStopOfACopyNeverSentTakesTheRowAway()
    {
        Recording recording = moving.Kept(Bulk);
        moving.Moves.Hold(moving.Asked(recording, Shelf).Begun(moving.Now).ToBeStopped(moving.Now));

        await moving.TickAsync();

        Assert.Empty(moving.Moves.Rows);
        Assert.Empty(moving.Driver.Begun);
    }

    [Theory(DisplayName = "9.2: a driver that does not declare recordingDisks, or does not answer, is asked nothing more, and every row stays as it is")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnOlderDriverOrASilentOneChangesNothing(bool older)
    {
        Recording waiting = moving.Kept(Bulk);
        Recording copying = moving.Kept(Bulk);
        Recording switched = moving.Kept(Attic);
        await moving.SwitchedAsync(switched, Shelf);
        RecordingRead reading = moving.Mounts.Reads.Begin(switched.Id, Shelf);
        moving.Asked(copying, Shelf);
        await moving.TickAsync();
        moving.Asked(waiting, Shelf);
        reading.Dispose();
        int begunBefore = moving.Driver.Begun.Count;
        moving.Driver.DeclaresMoves = !older;
        moving.Driver.Unreachable = !older;

        RecordingMoveRun run = await moving.TickAsync();

        Assert.False(run.ChangedSomething);
        Assert.Equal(
            (RecordingMoveStep.Waiting, RecordingMoveStep.Copying, RecordingMoveStep.Switched),
            (moving.Row(waiting).Step, moving.Row(copying).Step, moving.Row(switched).Step));
        Assert.Equal(begunBefore, moving.Driver.Begun.Count);
        Assert.Empty(moving.Driver.ErasuresAsked);
        Assert.Equal(0, moving.Driver.Stops);
    }

    [Fact(DisplayName = "7.4: a row that is no longer waiting when the round would begin it, because a deletion took it first, is not copied")]
    public async Task ARowADeletionTookFirstIsNotCopied()
    {
        Recording recording = moving.Kept(Bulk);
        moving.Asked(recording, Shelf);
        moving.Moves.BeforeStep = (before, _) => before.Step is not RecordingMoveStep.Waiting;

        RecordingMoveRun run = await moving.TickAsync();

        Assert.Empty(moving.Driver.Begun);
        Assert.Equal(RecordingMoveStep.Waiting, moving.Row(recording).Step);
        Assert.False(run.ChangedSomething);
    }

    [Fact(DisplayName = "7.2 step 5: a recording's row written by another in the middle of the switch ends that step quietly, and the round still says what else it did")]
    public async Task ARecordingWrittenByAnotherDuringTheSwitchIsTriedAgain()
    {
        Recording recording = moving.Kept(Bulk);
        Recording other = moving.Kept(Attic);
        await moving.SwitchedAsync(other, Shelf);
        RecordingRead reading = moving.Mounts.Reads.Begin(other.Id, Shelf);
        moving.Asked(recording, Shelf);
        await moving.TickAsync();
        moving.Driver.Places();
        reading.Dispose();
        moving.Recordings.RefusingToSave = new DbUpdateConcurrencyException("Another wrote the row.");

        RecordingMoveRun run = await moving.TickAsync();

        Assert.Equal((0, 1), (run.Switched, run.Finished));
        Assert.Equal(Bulk, moving.Mounts.Reads.Now(recording.Id, Bulk));
        Assert.Equal(RecordingMoveStep.Done, moving.Row(other).Step);
    }

    [Fact(DisplayName = "a round with nothing asked for asks the driver nothing")]
    public async Task ARoundWithNothingAskedForAsksTheDriverNothing()
    {
        moving.Kept(Bulk);

        RecordingMoveRun run = await moving.TickAsync();

        Assert.False(run.ChangedSomething);
        Assert.Equal(0, moving.Driver.Listings);
    }
}
