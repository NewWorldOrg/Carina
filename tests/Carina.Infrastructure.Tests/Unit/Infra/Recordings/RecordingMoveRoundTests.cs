using Carina.Domain.Recordings;
using Carina.Infrastructure.Recordings;
using Carina.Infrastructure.Tests.Fixtures.Recordings;

using Microsoft.EntityFrameworkCore;

using Puppis.Contracts;

using static Carina.Infrastructure.Tests.Fixtures.Recordings.RecordingMoveHarness;

namespace Carina.Infrastructure.Tests.Unit.Infra.Recordings;

[Trait("Category", "Unit")]
public sealed class RecordingMoveRoundTests : IDisposable
{
    private static readonly TimeSpan PastTheRest = RecordingMoveSettings.Default.RestAfterBeingPutBack + TimeSpan.FromSeconds(1);

    private readonly RecordingMoveHarness moving = new();

    public void Dispose() => moving.Dispose();

    private void BothDisksGo()
    {
        moving.Driver.Away.Add(Bulk.Value);
        moving.Driver.Away.Add(Shelf.Value);
        moving.TheAppLosesSightOf(Bulk);
        moving.TheAppLosesSightOf(Shelf);
    }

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

    [Theory(DisplayName = "7.3 row 4: rows whose disk is away never hold up a move between two disks that are there, however many of them were asked for first: one of them is tried, and the same round begins the other")]
    [InlineData(SessionRefusalTitles.OutputUnavailable)]
    [InlineData(SessionRefusalTitles.UnknownOutputRoot)]
    [InlineData(MoveProblems.DiskIsRecording)]
    public async Task RowsWhoseDiskIsAwayNeverHoldUpTheOthersHoweverMany(string said)
    {
        Recording[] away = [.. Enumerable.Range(0, 20).Select(_ => moving.Kept(Attic))];
        Recording free = moving.Kept(Bulk);

        foreach (Recording recording in away)
        {
            moving.Asked(recording, Shelf);
        }

        moving.Asked(free, Shelf);
        moving.Driver.Away.Add(Attic.Value);
        moving.Driver.AwayAnswer = said;

        RecordingMoveRun run = await moving.TickAsync();

        Assert.Equal(RecordingMoveStep.Copying, moving.Row(free).Step);
        Assert.All(away, recording => Assert.Equal(RecordingMoveStep.Waiting, moving.Row(recording).Step));
        Assert.Equal([Attic.Value, Bulk.Value], moving.Driver.Begun.Select(asked => asked.From));
        Assert.True(run.ChangedSomething);
    }

    [Fact(DisplayName = "7.3 row 4: while every row waits for a disk that is away, the driver is asked for that disk once a minute, and no round says that something changed")]
    public async Task RowsThatOnlyWaitForADiskSayNothingChanged()
    {
        foreach (Recording recording in Enumerable.Range(0, 20).Select(_ => moving.Kept(Attic)).ToArray())
        {
            moving.Asked(recording, Shelf);
        }

        moving.Driver.Away.Add(Attic.Value);
        List<bool> changed = [];

        for (int round = 0; round < 24; round++)
        {
            changed.Add((await moving.TickAsync()).ChangedSomething);
            moving.Clock.Turn(RecordingMoveSettings.Default.BetweenTicks);
        }

        Assert.DoesNotContain(true, changed);
        Assert.Equal(2, moving.Driver.Begun.Count);
        Assert.All(moving.Moves.Rows, row => Assert.Equal(RecordingMoveStep.Waiting, row.Step));
    }

    [Fact(DisplayName = "7.3 row 4: once a disk was away, its rows are tried after the rows of disks nothing was wrong with, so a disk that keeps the driver waiting is not asked for first every minute, and they move once it is back")]
    public async Task RowsOfADiskThatWasAwayAreTriedAfterTheOthers()
    {
        Recording away = moving.Kept(Attic);
        moving.Asked(away, Shelf);
        moving.Driver.Away.Add(Attic.Value);
        await moving.TickAsync();
        Recording free = moving.Kept(Bulk);
        moving.Asked(free, Shelf);
        moving.Clock.Turn(PastTheRest);

        await moving.TickAsync();

        Assert.Equal(RecordingMoveStep.Copying, moving.Row(free).Step);
        Assert.Equal([Attic.Value, Bulk.Value], moving.Driver.Begun.Select(asked => asked.From));

        moving.Driver.Away.Clear();
        moving.Driver.Places();
        await moving.TickAsync();

        Assert.Equal(RecordingMoveStep.Copying, moving.Row(away).Step);
    }

    [Fact(DisplayName = "7.3 row 4: a copy ended by its disk going away says that something changed, and the next row between the same two disks is not tried until the disks have rested")]
    public async Task ACopyEndedByADiskGoingAwayLetsItsDisksRest()
    {
        Recording first = moving.Kept(Attic);
        Recording second = moving.Kept(Attic);
        moving.Asked(first, Shelf);
        moving.Asked(second, Shelf);
        await moving.TickAsync();
        moving.Driver.Fails(SessionRefusalTitles.OutputUnavailable);
        moving.Driver.Away.Add(Attic.Value);

        RecordingMoveRun ended = await moving.TickAsync();

        Assert.True(ended.ChangedSomething);
        Assert.Equal((0, 1), (ended.Begun, ended.PutBack));
        Assert.Single(moving.Driver.Begun);

        moving.Clock.Turn(PastTheRest);
        await moving.TickAsync();

        Assert.Equal(2, moving.Driver.Begun.Count);
    }

    [Fact(DisplayName = "7.3 row 4: recordings the driver answers for as if their disk were away, while the other recordings between the same two disks can be copied, are tried last, so each of them holds the others up for one rest and no longer")]
    public async Task RecordingsRefusedOnTheirOwnDoNotHoldUpTheOthersOfTheirDisks()
    {
        Recording[] refused = [moving.Kept(Bulk), moving.Kept(Bulk)];
        Recording[] free = [moving.Kept(Bulk), moving.Kept(Bulk)];

        foreach (Recording recording in refused.Concat(free))
        {
            moving.Asked(recording, Shelf);
        }

        moving.Driver.UnreadableRecordings.UnionWith(refused.Select(recording => recording.Id.Wire));
        await moving.TickAsync();
        List<RecordingMoveStep> first = [];
        List<RecordingMoveStep> second = [];

        for (int rest = 0; rest < 2; rest++)
        {
            moving.Clock.Turn(PastTheRest);
            await moving.TickAsync();
            first.Add(moving.Row(free[0]).Step);
            second.Add(moving.Row(free[1]).Step);
        }

        moving.Driver.Places();
        await moving.TickAsync();

        Assert.Equal([RecordingMoveStep.Waiting, RecordingMoveStep.Copying], first);
        Assert.Equal([RecordingMoveStep.Waiting, RecordingMoveStep.Waiting], second);
        Assert.Equal(RecordingMoveStep.Copying, moving.Row(free[1]).Step);
        Assert.All(refused, recording => Assert.Equal(RecordingMoveStep.Waiting, moving.Row(recording).Step));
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

    [Theory(DisplayName = "7.4 stop: a stop does not wait for a disk that will not let go of the old file — the row is taken away, the recording stays on the disk it was moved to, and the old file is left for the ledger check, whether the stop came before the first refusal or after it")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AStopDoesNotWaitForADiskThatKeepsTheOldFile(bool refusedBefore)
    {
        Recording recording = moving.Kept(Bulk);
        await moving.SwitchedAsync(recording, Shelf);
        moving.Driver.RefusingToErase = SessionRefusalTitles.FileLeftBehind;

        if (refusedBefore)
        {
            await moving.TickAsync();
        }

        await moving.Service.StopAsync(MoveWish.EverythingOn(Bulk), CancellationToken.None);
        RecordingMoveRun run = await moving.TickAsync();

        Assert.Null(moving.RowOrNone(recording));
        Assert.Equal((Shelf, 1, 0), (recording.OutputRoot, run.Removed, run.Failed));
        Assert.True(moving.Driver.Has(Bulk, recording.Id) && moving.Driver.Has(Shelf, recording.Id));
    }

    [Fact(DisplayName = "7.4 stop: with the old file kept by its disk, a stop changes nothing while this process does not see the disk the recording was moved to, and takes the row away once it does")]
    public async Task AStopWithTheOldFileKeptWaitsUntilTheTargetIsSeen()
    {
        Recording recording = moving.Kept(Bulk);
        await moving.SwitchedAsync(recording, Shelf);
        moving.Driver.RefusingToErase = SessionRefusalTitles.FileLeftBehind;
        moving.TheAppLosesSightOf(Shelf);
        await moving.Service.StopAsync(MoveWish.EverythingOn(Bulk), CancellationToken.None);

        RecordingMoveRun run = await moving.TickAsync();

        Assert.False(run.ChangedSomething);
        Assert.Equal((Shelf, RecordingMoveStep.Switched), (recording.OutputRoot, moving.Row(recording).Step));

        moving.TheAppSeesAgain(Shelf, recording.Id);
        await moving.TickAsync();

        Assert.Null(moving.RowOrNone(recording));
        Assert.Equal(Shelf, recording.OutputRoot);
    }

    [Theory(DisplayName = "7.4 stop: a stop waits for an old file the driver cannot remove only for now — the recording is being written, or the driver gave no answer — and the file is removed once it can be")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AStopWaitsForAnOldFileKeptOnlyForNow(bool refused)
    {
        Recording recording = moving.Kept(Bulk);
        await moving.SwitchedAsync(recording, Shelf);
        moving.Driver.RefusingToErase = refused ? SessionRefusalTitles.RecordingInProgress : null;
        moving.Driver.Unreachable = !refused;
        await moving.Service.StopAsync(MoveWish.EverythingOn(Bulk), CancellationToken.None);

        await moving.TickAsync();

        Assert.Equal((RecordingMoveStep.Switched, true), (moving.Row(recording).Step, moving.Row(recording).StopAsked));

        moving.Driver.RefusingToErase = null;
        moving.Driver.Unreachable = false;
        await moving.TickAsync();

        Assert.Equal(RecordingMoveStep.Done, moving.Row(recording).Step);
        Assert.False(moving.Driver.Has(Bulk, recording.Id));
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

        await moving.Service.StopAsync(MoveWish.EverythingOn(Bulk), CancellationToken.None);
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

        await moving.Service.StopAsync(MoveWish.EverythingOn(Bulk), CancellationToken.None);
        await moving.TickAsync();

        Assert.Null(moving.RowOrNone(recording));
        Assert.Equal(Bulk, recording.OutputRoot);
        Assert.Equal(Bulk, moving.Mounts.Reads.Now(recording.Id, Shelf));
        Assert.True(moving.Driver.Has(Bulk, recording.Id));
    }

    [Theory(DisplayName = "7.3 row 8: an encode or a read of the recording that waits for the target disk does not keep a stop waiting too — the recording goes back to the disk it left, and nothing was asked to be removed")]
    [InlineData("encoded")]
    [InlineData("read")]
    public async Task AStopDoesNotWaitForAnEncodeThatWaitsForTheTargetDisk(string because)
    {
        Recording recording = moving.Kept(Bulk);
        await moving.SwitchedAsync(recording, Shelf);
        using RecordingRead? reading = because == "read" ? moving.Mounts.Reads.Begin(recording.Id, Shelf) : null;

        if (because == "encoded")
        {
            moving.Encodes.UnderWay.Add(recording.Id);
        }

        moving.Driver.Away.Add(Shelf.Value);
        moving.TheAppLosesSightOf(Shelf);

        RecordingMoveRun waited = await moving.TickAsync();

        Assert.False(waited.ChangedSomething);
        Assert.Equal(RecordingMoveStep.Switched, moving.Row(recording).Step);

        await moving.Service.StopAsync(MoveWish.EverythingOn(Bulk), CancellationToken.None);
        RecordingMoveRun stopped = await moving.TickAsync();

        Assert.Null(moving.RowOrNone(recording));
        Assert.Equal((Bulk, 1), (recording.OutputRoot, stopped.Removed));
        Assert.True(moving.Driver.Has(Bulk, recording.Id));
        Assert.Empty(moving.Driver.ErasuresAsked);
    }

    [Fact(DisplayName = "7.3 row 8: an encode that waits for a target disk the driver measures and this process does not see does not keep a stop waiting either — the recording goes back to the disk it left, which still holds its file, and nothing was asked to be removed")]
    public async Task AStopDoesNotWaitForAnEncodeThatWaitsForATargetOnlyTheDriverSees()
    {
        Recording recording = moving.Kept(Bulk);
        await moving.SwitchedAsync(recording, Shelf);
        moving.Encodes.UnderWay.Add(recording.Id);
        moving.TheAppLosesSightOf(Shelf);

        RecordingMoveRun waited = await moving.TickAsync();

        Assert.False(waited.ChangedSomething);

        await moving.Service.StopAsync(MoveWish.EverythingOn(Bulk), CancellationToken.None);
        RecordingMoveRun stopped = await moving.TickAsync();

        Assert.Null(moving.RowOrNone(recording));
        Assert.Equal((Bulk, 1), (recording.OutputRoot, stopped.Removed));
        Assert.True(moving.Driver.Has(Bulk, recording.Id) && moving.Driver.Has(Shelf, recording.Id));
        Assert.Empty(moving.Driver.ErasuresAsked);
    }

    [Fact(DisplayName = "7.3 row 8: while an encode still reads the recording at the target, which this process sees, a stop waits for the encode, whatever the driver says of the disk")]
    public async Task AStopWaitsForAnEncodeThatStillReadsTheTarget()
    {
        Recording recording = moving.Kept(Bulk);
        await moving.SwitchedAsync(recording, Shelf);
        moving.Encodes.UnderWay.Add(recording.Id);
        moving.Driver.Away.Add(Shelf.Value);
        await moving.Service.StopAsync(MoveWish.EverythingOn(Bulk), CancellationToken.None);

        RecordingMoveRun run = await moving.TickAsync();

        Assert.False(run.ChangedSomething);
        Assert.Equal((Shelf, true), (recording.OutputRoot, moving.Row(recording).StopAsked));

        moving.Driver.Away.Clear();
        await moving.TickAsync();

        Assert.Equal(RecordingMoveStep.Switched, moving.Row(recording).Step);
        Assert.Empty(moving.Driver.ErasuresAsked);
    }

    [Fact(DisplayName = "7.3 rows 7 and 9: with the source disk gone and no file on the target the driver says is there, a stop does not leave the recording on a disk without it — it is read from the disk it left again and the row fails with targetNotInPlace")]
    public async Task AStopWithTheSourceGoneLooksForTheFileAtTheTarget()
    {
        Recording recording = moving.Kept(Bulk);
        await moving.SwitchedAsync(recording, Shelf);
        moving.Driver.Loses(Shelf, recording.Id);
        moving.Driver.Away.Add(Bulk.Value);
        moving.Mounts.SecondLook = root => OutputRootSecondLook.Seen(moving.Mounts.WhereIs(root)!);
        await moving.Service.StopAsync(MoveWish.EverythingOn(Bulk), CancellationToken.None);

        RecordingMoveRun run = await moving.TickAsync();

        Assert.Equal(Bulk, recording.OutputRoot);
        Assert.Equal(MoveProblems.TargetNotInPlace, moving.Row(recording).WhyItFailed);
        Assert.Equal((1, 0), (run.Failed, run.Removed));
    }

    [Fact(DisplayName = "7.3: a configured root without the file looks the same when its mount is gone, so with the source disk gone as well a stop fails the row and nothing more — the recording stays on the disk it was moved to, where its file is once the disk is mounted again")]
    public async Task AStopWithTheSourceGoneDoesNotTakeAnEmptyConfiguredRootForALostFile()
    {
        Recording recording = moving.Kept(Bulk);
        await moving.SwitchedAsync(recording, Shelf);
        moving.Driver.Loses(Bulk, recording.Id);
        moving.Driver.Loses(Shelf, recording.Id);
        moving.Driver.Away.Add(Bulk.Value);
        await moving.Service.StopAsync(MoveWish.EverythingOn(Bulk), CancellationToken.None);

        RecordingMoveRun run = await moving.TickAsync();

        Assert.Equal(Shelf, recording.OutputRoot);
        Assert.Equal(MoveProblems.TargetNotInPlace, moving.Row(recording).WhyItFailed);
        Assert.Equal((1, 0), (run.Failed, run.Removed));
    }

    [Fact(DisplayName = "7.3 row 7: while this process does not see the target disk, it cannot tell whether the file is there, so a stop with the source disk gone changes nothing yet; once the disk is seen the row is taken away")]
    public async Task AStopWithTheSourceGoneWaitsUntilTheTargetIsSeen()
    {
        Recording recording = moving.Kept(Bulk);
        await moving.SwitchedAsync(recording, Shelf);
        moving.Driver.Away.Add(Bulk.Value);
        moving.TheAppLosesSightOf(Shelf);
        await moving.Service.StopAsync(MoveWish.EverythingOn(Bulk), CancellationToken.None);

        RecordingMoveRun run = await moving.TickAsync();

        Assert.False(run.ChangedSomething);
        Assert.Equal((Shelf, RecordingMoveStep.Switched), (recording.OutputRoot, moving.Row(recording).Step));

        moving.TheAppSeesAgain(Shelf, recording.Id);
        await moving.TickAsync();

        Assert.Null(moving.RowOrNone(recording));
        Assert.Equal(Shelf, recording.OutputRoot);
    }

    [Fact(DisplayName = "7.3 (switched, source already removed, target disk gone): the removal the app never heard the answer of took the file, so a stop does not put the recording back on a disk that no longer holds it — the row fails with sourceMissing, the recording stays on the disk it was moved to, and the same stop again changes nothing")]
    public async Task AStopDoesNotPutARecordingBackWhereItsFileIsGone()
    {
        Recording recording = moving.Kept(Bulk);
        await moving.SwitchedAsync(recording, Shelf);
        moving.Driver.Loses(Bulk, recording.Id);
        moving.Driver.Away.Add(Shelf.Value);
        await moving.Service.StopAsync(MoveWish.EverythingOn(Bulk), CancellationToken.None);

        RecordingMoveRun run = await moving.TickAsync();

        Assert.Equal(Shelf, recording.OutputRoot);
        Assert.Equal(MoveProblems.SourceMissing, moving.Row(recording).WhyItFailed);
        Assert.Equal((1, 0), (run.Failed, run.Removed));

        await moving.Service.StopAsync(MoveWish.EverythingOn(Bulk), CancellationToken.None);
        RecordingMoveRun again = await moving.TickAsync();

        Assert.False(again.ChangedSomething);
        Assert.Equal(Shelf, recording.OutputRoot);
        Assert.Equal(MoveProblems.SourceMissing, moving.Row(recording).WhyItFailed);
    }

    [Fact(DisplayName = "7.3 row 8: while this process does not see the disk the recording left, it cannot tell whether the file is still there, so a stop neither puts the recording back nor fails the row; once the disk is seen again the recording is put back")]
    public async Task AStopWaitsWhileTheDiskTheRecordingLeftIsOutOfSight()
    {
        Recording recording = moving.Kept(Bulk);
        await moving.SwitchedAsync(recording, Shelf);
        moving.Driver.Away.Add(Shelf.Value);
        moving.TheAppLosesSightOf(Bulk);
        await moving.Service.StopAsync(MoveWish.EverythingOn(Bulk), CancellationToken.None);

        RecordingMoveRun run = await moving.TickAsync();

        Assert.False(run.ChangedSomething);
        Assert.Equal((RecordingMoveStep.Switched, true), (moving.Row(recording).Step, moving.Row(recording).StopAsked));
        Assert.Equal(Shelf, recording.OutputRoot);

        moving.TheAppSeesAgain(Bulk, recording.Id);
        await moving.TickAsync();

        Assert.Null(moving.RowOrNone(recording));
        Assert.Equal(Bulk, recording.OutputRoot);
    }

    [Fact(DisplayName = "7.3 rows 7 and 8: with both disks gone, or the driver not saying which is there, a stop changes nothing yet")]
    public async Task AStopWithBothDisksGoneChangesNothingYet()
    {
        Recording recording = moving.Kept(Bulk);
        await moving.SwitchedAsync(recording, Shelf);
        moving.Driver.Away.Add(Bulk.Value);
        moving.Driver.Away.Add(Shelf.Value);
        await moving.Service.StopAsync(MoveWish.EverythingOn(Bulk), CancellationToken.None);

        await moving.TickAsync();

        Assert.Equal(RecordingMoveStep.Switched, moving.Row(recording).Step);
        Assert.Equal(Shelf, recording.OutputRoot);
    }

    [Theory(DisplayName = "7.3 rows 7 and 8: a stop waits a minute for either of two disks that are both gone, and then the row is taken away with the recording left on the disk its row names, an encode or a read that waits for that disk or not")]
    [InlineData("nothing")]
    [InlineData("encoded")]
    [InlineData("read")]
    public async Task AStopWithBothDisksGoneForGoodTakesTheRowAway(string because)
    {
        Recording recording = moving.Kept(Bulk);
        await moving.SwitchedAsync(recording, Shelf);
        using RecordingRead? reading = because == "read" ? moving.Mounts.Reads.Begin(recording.Id, Shelf) : null;

        if (because == "encoded")
        {
            moving.Encodes.UnderWay.Add(recording.Id);
        }

        BothDisksGo();
        await moving.Service.StopAsync(MoveWish.EverythingOn(Bulk), CancellationToken.None);

        await moving.TickAsync();
        moving.Clock.Turn(RecordingMoveRound.WaitForEitherDisk - TimeSpan.FromSeconds(1));
        RecordingMoveRun waited = await moving.TickAsync();

        Assert.False(waited.ChangedSomething);
        Assert.Equal((RecordingMoveStep.Switched, true), (moving.Row(recording).Step, moving.Row(recording).StopAsked));

        moving.Clock.Turn(TimeSpan.FromSeconds(1));
        RecordingMoveRun ended = await moving.TickAsync();

        Assert.Null(moving.RowOrNone(recording));
        Assert.Equal((Shelf, 1, 0), (recording.OutputRoot, ended.Removed, ended.Failed));
    }

    [Fact(DisplayName = "7.3 rows 7 and 8: without a stop, a row whose two disks are both gone waits for them however long it takes")]
    public async Task WithoutAStopARowWaitsForBothDisksHoweverLong()
    {
        Recording recording = moving.Kept(Bulk);
        await moving.SwitchedAsync(recording, Shelf);
        BothDisksGo();

        await moving.TickAsync();
        moving.Clock.Turn(TimeSpan.FromDays(1));
        RecordingMoveRun run = await moving.TickAsync();

        Assert.False(run.ChangedSomething);
        Assert.Equal((Shelf, RecordingMoveStep.Switched), (recording.OutputRoot, moving.Row(recording).Step));
    }

    [Theory(DisplayName = "7.3 rows 7 and 8: the minute a stop waits for either of two disks is counted from the last time one of them answered, so a disk that answered in between, or an app that started again, starts it over")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheMinuteForEitherDiskStartsOverOnceOneAnswered(bool oneAnswered)
    {
        Recording recording = moving.Kept(Bulk);
        await moving.SwitchedAsync(recording, Shelf);
        BothDisksGo();
        await moving.Service.StopAsync(MoveWish.EverythingOn(Bulk), CancellationToken.None);
        await moving.TickAsync();
        moving.Clock.Turn(RecordingMoveRound.WaitForEitherDisk);

        if (oneAnswered)
        {
            moving.Driver.Away.Clear();
            moving.Driver.RefusingToErase = SessionRefusalTitles.RecordingInProgress;
            await moving.TickAsync();
            moving.Driver.RefusingToErase = null;
            moving.Driver.Away.Add(Bulk.Value);
            moving.Driver.Away.Add(Shelf.Value);
        }
        else
        {
            moving.TheAppStartsAgain();
        }

        RecordingMoveRun run = await moving.TickAsync();

        Assert.False(run.ChangedSomething);
        Assert.Equal((Shelf, RecordingMoveStep.Switched), (recording.OutputRoot, moving.Row(recording).Step));

        moving.Clock.Turn(RecordingMoveRound.WaitForEitherDisk);
        await moving.TickAsync();

        Assert.Null(moving.RowOrNone(recording));
    }

    [Fact(DisplayName = "7.3 row 8: when only the disk the recording left comes back within the minute, a stop puts the recording back on it")]
    public async Task ADiskBackWithinTheMinuteGetsTheRecordingBack()
    {
        Recording recording = moving.Kept(Bulk);
        await moving.SwitchedAsync(recording, Shelf);
        BothDisksGo();
        await moving.Service.StopAsync(MoveWish.EverythingOn(Bulk), CancellationToken.None);
        await moving.TickAsync();

        moving.Clock.Turn(RecordingMoveRound.WaitForEitherDisk - TimeSpan.FromSeconds(1));
        moving.Driver.Away.Remove(Bulk.Value);
        moving.TheAppSeesAgain(Bulk, recording.Id);
        await moving.TickAsync();

        Assert.Null(moving.RowOrNone(recording));
        Assert.Equal(Bulk, recording.OutputRoot);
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

    [Theory(DisplayName = "7.4: a recording that is over and only waits for its file to be weighed, on a disk this process does not see, writes to no disk any more, so it holds no move of another recording from or to that disk")]
    [InlineData("bulk")]
    [InlineData("shelf-a-0a1b2c3d")]
    public async Task ARecordingThatOnlyWaitsToBeWeighedHoldsNoMove(string recordedOn)
    {
        Recording unweighed = moving.OverAndUnweighed(new OutputRoot(recordedOn));
        Recording recording = moving.Kept(Bulk);
        moving.Asked(recording, Shelf);

        await moving.TickAsync();

        Assert.Equal(RecordingMoveStep.Copying, moving.Row(recording).Step);

        await moving.TickAsync();

        Assert.Equal((RecordingMoveStep.Copying, 0), (moving.Row(recording).Step, moving.Driver.Stops));
        Assert.True(unweighed.IsInFlight);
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
            OutputRoot cellar = new("cellar-c-55667788");
            moving.Moves.Hold(RecordingMove.Asked(free.Id, Bulk, cellar, Size, moving.Now.AddSeconds(9)));
            moving.Driver.Disks.Add(cellar.Value);
            moving.TheDriverFinds(cellar, "cellar-c");
        }

        await moving.TickAsync();

        Assert.Equal(
            (RecordingMoveStep.Waiting, RecordingMoveStep.Copying),
            (moving.Row(busy).Step, moving.Row(free).Step));
        Assert.Equal([free.Id.Wire], moving.Driver.Copies.Select(asked => asked.RecordingId));
    }

    [Fact(DisplayName = "1.5: the copy of a recording being thrown away is not begun and the driver is not asked, the next recording is moved first, and the recording is copied once the throwing away has let go")]
    public async Task TheCopyOfARecordingBeingThrownAwayIsNotBegun()
    {
        Recording thrown = moving.Kept(Attic);
        Recording free = moving.Kept(Bulk);
        moving.Asked(thrown, Shelf);
        moving.Asked(free, Attic);

        using (moving.Disposals.Begin(thrown.Id))
        {
            await moving.TickAsync();
        }

        Assert.Equal(
            (RecordingMoveStep.Waiting, RecordingMoveStep.Copying),
            (moving.Row(thrown).Step, moving.Row(free).Step));
        Assert.Equal([free.Id.Wire], moving.Driver.Copies.Select(asked => asked.RecordingId));

        moving.Driver.Places();
        await moving.TickAsync();
        await moving.TickAsync();

        Assert.Equal(RecordingMoveStep.Copying, moving.Row(thrown).Step);
    }

    [Fact(DisplayName = "1.5: a copy placed while the recording is being thrown away is not switched, and is switched the round after the throwing away has let go")]
    public async Task ACopyPlacedWhileTheRecordingIsThrownAwayIsNotSwitched()
    {
        Recording recording = moving.Kept(Bulk);
        moving.Asked(recording, Shelf);
        await moving.TickAsync();
        moving.Driver.Places();

        using (moving.Disposals.Begin(recording.Id))
        {
            RecordingMoveRun held = await moving.TickAsync();

            Assert.Equal((RecordingMoveStep.Copying, 0), (moving.Row(recording).Step, held.Switched));
            Assert.Equal(Bulk, recording.OutputRoot);
        }

        await moving.TickAsync();

        Assert.Equal(RecordingMoveStep.Switched, moving.Row(recording).Step);
        Assert.Equal(Shelf, recording.OutputRoot);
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

    [Fact(DisplayName = "7.4, 9.3: a recording is not copied to a disk the driver found and this process does not see, since it could not be played from there; the driver is not asked for the copy, a recording bound for another disk goes first, and it is copied once the disk is seen")]
    public async Task NoCopyIsBegunToADiskOutOfSight()
    {
        moving.TheDriverFinds(Shelf, "shelf-a");
        Recording unseen = moving.Kept(Bulk);
        Recording free = moving.Kept(Bulk);
        moving.Asked(unseen, Shelf);
        moving.Asked(free, Attic);
        moving.TheAppLosesSightOf(Shelf);

        await moving.TickAsync();

        Assert.Equal(
            (RecordingMoveStep.Waiting, RecordingMoveStep.Copying),
            (moving.Row(unseen).Step, moving.Row(free).Step));
        Assert.Equal([Attic.Value], moving.Driver.Begun.Select(asked => asked.To));

        moving.TheAppSeesAgain(Shelf);
        moving.Driver.Places();
        moving.Clock.Turn(PastTheRest);
        await moving.TickAsync();

        Assert.Equal(RecordingMoveStep.Copying, moving.Row(unseen).Step);
    }

    [Fact(DisplayName = "7.4: while every row waits for a disk this process does not see, the driver is asked for its disks once a minute, which makes it write to each of them, and no round says that something changed")]
    public async Task RowsThatWaitToSeeADiskAskForItOnceAMinute()
    {
        moving.TheDriverFinds(Shelf, "shelf-a");
        moving.Asked(moving.Kept(Bulk), Shelf);
        moving.Asked(moving.Kept(Bulk), Shelf);
        moving.TheAppLosesSightOf(Shelf);
        List<bool> changed = [];

        for (int round = 0; round < 24; round++)
        {
            changed.Add((await moving.TickAsync()).ChangedSomething);
            moving.Clock.Turn(RecordingMoveSettings.Default.BetweenTicks);
        }

        Assert.DoesNotContain(true, changed);
        Assert.Equal(2, moving.Driver.DiskListings);
        Assert.Empty(moving.Driver.Begun);
    }

    [Theory(DisplayName = "7.4: the driver is asked for its disks only when a copy could begin: not while a programme is recorded to the disk, a start is close by, the recording is encoded or a copy is under way")]
    [InlineData("nothing", 1)]
    [InlineData("written", 0)]
    [InlineData("start near", 0)]
    [InlineData("encoded", 0)]
    [InlineData("copied", 0)]
    public async Task TheDriverIsAskedForItsDisksOnlyWhenACopyCouldBegin(string because, int listings)
    {
        moving.TheDriverFinds(Shelf, "shelf-a");

        if (because == "copied")
        {
            moving.Asked(moving.Kept(Bulk), Attic);
            await moving.TickAsync();
        }

        Recording recording = because == "written" ? moving.BeingWritten(Bulk) : moving.Kept(Bulk);
        moving.Asked(recording, Shelf);

        if (because == "start near")
        {
            moving.Reservations.Holding(RecordingTickFixture.Due(1, moving.Now.AddMinutes(1), moving.Now.AddMinutes(31)));
        }

        if (because == "encoded")
        {
            moving.Encodes.UnderWay.Add(recording.Id);
        }

        int before = moving.Driver.DiskListings;
        await moving.TickAsync();

        Assert.Equal(listings, moving.Driver.DiskListings - before);
    }

    [Fact(DisplayName = "7.4: a recording leaves a disk this process does not see, since the driver does the copying")]
    public async Task ARecordingLeavesADiskOutOfSight()
    {
        moving.TheDriverFinds(Attic, "attic-b");
        Recording recording = moving.Kept(Attic);
        moving.Asked(recording, Bulk);
        moving.TheAppLosesSightOf(Attic);

        await moving.TickAsync();

        Assert.Equal(RecordingMoveStep.Copying, moving.Row(recording).Step);
    }

    [Fact(DisplayName = "7.4: a copy under way goes on when this process loses sight of the disk it goes to, is switched and has its old file removed")]
    public async Task ACopyUnderWayGoesOnToADiskOutOfSight()
    {
        moving.TheDriverFinds(Shelf, "shelf-a");
        Recording recording = moving.Kept(Bulk);
        moving.Asked(recording, Shelf);
        await moving.TickAsync();
        moving.TheAppLosesSightOf(Shelf);

        await moving.TickAsync();
        RecordingMoveStep copied = moving.Row(recording).Step;
        moving.Driver.Places();
        await moving.TickAsync();
        RecordingMoveStep placed = moving.Row(recording).Step;
        await moving.TickAsync();

        Assert.Equal(
            (RecordingMoveStep.Copying, RecordingMoveStep.Switched, RecordingMoveStep.Done),
            (copied, placed, moving.Row(recording).Step));
    }

    [Fact(DisplayName = "7.4: while the driver does not say which disks it finds, no copy is begun to one of them, and one to a configured root is")]
    public async Task WithoutTheDriversDisksOnlyAConfiguredRootIsCopiedTo()
    {
        moving.TheDriverFinds(Shelf, "shelf-a");
        moving.Driver.KeepsItsDisksToItself = true;
        Recording toAFoundDisk = moving.Kept(Bulk);
        Recording toAConfiguredRoot = moving.Kept(Bulk);
        moving.Asked(toAFoundDisk, Shelf);
        moving.Asked(toAConfiguredRoot, Attic);

        await moving.TickAsync();

        Assert.Equal(
            (RecordingMoveStep.Waiting, RecordingMoveStep.Copying),
            (moving.Row(toAFoundDisk).Step, moving.Row(toAConfiguredRoot).Step));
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
        await moving.Service.StopAsync(MoveWish.EverythingOn(Bulk), CancellationToken.None);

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
        await moving.Service.StopAsync(MoveWish.EverythingOn(Bulk), CancellationToken.None);

        await moving.TickAsync();

        Assert.Equal(RecordingMoveStep.Switched, moving.Row(recording).Step);
        Assert.Equal(Shelf, recording.OutputRoot);

        await moving.TickAsync();

        Assert.Equal(RecordingMoveStep.Done, moving.Row(recording).Step);
        Assert.False(moving.Driver.Has(Bulk, recording.Id));
    }

    [Fact(DisplayName = "7.4 stop: a copy that was renamed into place before the driver started again is not thrown away by a stop — the row is kept and the driver is not told to stop, it is asked again and checks the two files, an app that stops while it checks asks the same again, and that one recording is moved to the end")]
    public async Task AStopDoesNotThrowAwayACopyInPlaceThatTheDriverForgot()
    {
        Recording recording = moving.Kept(Bulk);
        moving.Asked(recording, Shelf);
        await moving.TickAsync();
        moving.Driver.Places();
        moving.Driver.StartsAgain();
        await moving.Service.StopAsync(MoveWish.EverythingOn(Bulk), CancellationToken.None);

        await moving.TickAsync();

        Assert.Equal(RecordingMoveStep.Copying, moving.RowOrNone(recording)?.Step);
        Assert.Equal((0, MoveStates.Verifying), (moving.Driver.Stops, moving.Driver.Last?.State));
        Assert.Single(moving.Driver.Copies);

        moving.TheAppStartsAgain();
        await moving.TickAsync();

        Assert.Equal(RecordingMoveStep.Copying, moving.RowOrNone(recording)?.Step);
        Assert.Equal((0, MoveStates.Verifying), (moving.Driver.Stops, moving.Driver.Last?.State));
        Assert.Single(moving.Driver.Copies);

        moving.Driver.Places();
        await moving.TickAsync();
        await moving.TickAsync();

        Assert.Equal(RecordingMoveStep.Done, moving.Row(recording).Step);
        Assert.Equal(Shelf, recording.OutputRoot);
        Assert.False(moving.Driver.Has(Bulk, recording.Id));
        Assert.True(moving.Driver.Has(Shelf, recording.Id));
    }

    [Fact(DisplayName = "7.4 stop: the same copy in place while a programme is recorded on one of its disks is neither thrown away nor checked yet — the row goes back to waiting, and it is checked and moved once the disk is free")]
    public async Task ACopyInPlaceToldToStopWaitsForARecordingToEnd()
    {
        Recording recording = moving.Kept(Bulk);
        moving.Asked(recording, Shelf);
        await moving.TickAsync();
        moving.Driver.Places();
        moving.Driver.StartsAgain();
        await moving.Service.StopAsync(MoveWish.EverythingOn(Bulk), CancellationToken.None);
        Recording written = moving.BeingWritten(Shelf);

        await moving.TickAsync();

        Assert.Equal(RecordingMoveStep.Waiting, moving.RowOrNone(recording)?.Step);
        Assert.True(moving.Driver.Has(Shelf, recording.Id));

        moving.Recordings.Rows.Remove(written);
        moving.Clock.Turn(PastTheRest);
        await moving.TickAsync();
        moving.Driver.Places();
        await moving.TickAsync();
        await moving.TickAsync();

        Assert.Equal(RecordingMoveStep.Done, moving.Row(recording).Step);
        Assert.Equal(Shelf, recording.OutputRoot);
    }

    [Fact(DisplayName = "7.4 stop: a stop is not forgotten while the row waits for a recording to end — when the copy in place is lost meanwhile, no new copy is made and the row is taken away")]
    public async Task AStopIsNotForgottenWhileTheRowWaitsForARecordingToEnd()
    {
        Recording recording = moving.Kept(Bulk);
        moving.Asked(recording, Shelf);
        await moving.TickAsync();
        moving.Driver.Places();
        moving.Driver.StartsAgain();
        await moving.Service.StopAsync(MoveWish.EverythingOn(Bulk), CancellationToken.None);
        Recording written = moving.BeingWritten(Shelf);

        await moving.TickAsync();

        Assert.Equal((RecordingMoveStep.Waiting, true), (moving.Row(recording).Step, moving.Row(recording).StopAsked));
        Assert.Equal(0, await moving.Service.StopAsync(MoveWish.EverythingOn(Bulk), CancellationToken.None));

        moving.Driver.Loses(Shelf, recording.Id);
        moving.Recordings.Rows.Remove(written);
        moving.TheAppStartsAgain();
        moving.Clock.Turn(PastTheRest);
        RecordingMoveRun run = await moving.TickAsync();

        Assert.Empty(moving.Moves.Rows);
        Assert.Single(moving.Driver.Copies);
        Assert.Equal((Bulk, 1), (recording.OutputRoot, run.Removed));
    }

    [Fact(DisplayName = "7.4 stop: a row told to stop that waits with its copy in place does not wait for a disk that is away either — it is taken away, and the recording stays on the disk its row names")]
    public async Task ARowToldToStopDoesNotWaitForADiskThatIsAway()
    {
        Recording recording = moving.Kept(Bulk);
        moving.Asked(recording, Shelf);
        await moving.TickAsync();
        moving.Driver.Places();
        moving.Driver.StartsAgain();
        await moving.Service.StopAsync(MoveWish.EverythingOn(Bulk), CancellationToken.None);
        moving.Driver.Away.Add(Bulk.Value);

        RecordingMoveRun run = await moving.TickAsync();

        Assert.Empty(moving.Moves.Rows);
        Assert.Equal((Bulk, 1), (recording.OutputRoot, run.Removed));
        Assert.True(moving.Driver.Has(Bulk, recording.Id) && moving.Driver.Has(Shelf, recording.Id));
    }

    [Fact(DisplayName = "7.4 stop: a row told to stop that waits with its copy in place does not wait for an encode that itself waits for the source disk — it is taken away, and the recording stays on the disk its row names")]
    public async Task ARowToldToStopDoesNotWaitForAnEncodeThatWaitsForItsSource()
    {
        Recording recording = moving.Kept(Bulk);
        await BackToWaitingWithItsCopyInPlaceAsync(recording);
        moving.Encodes.UnderWay.Add(recording.Id);
        moving.Driver.Away.Add(Bulk.Value);
        moving.TheAppLosesSightOf(Bulk);

        RecordingMoveRun run = await moving.TickAsync();

        Assert.Empty(moving.Moves.Rows);
        Assert.Equal((Bulk, 1), (recording.OutputRoot, run.Removed));
        Assert.True(moving.Driver.Has(Bulk, recording.Id) && moving.Driver.Has(Shelf, recording.Id));
    }

    [Fact(DisplayName = "7.4 stop: while an encode still reads the recording at its source, which this process sees, a row told to stop that waits with its copy in place waits for the encode")]
    public async Task ARowToldToStopWaitsForAnEncodeThatStillReadsItsSource()
    {
        Recording recording = moving.Kept(Bulk);
        await BackToWaitingWithItsCopyInPlaceAsync(recording);
        moving.Encodes.UnderWay.Add(recording.Id);

        RecordingMoveRun run = await moving.TickAsync();

        Assert.False(run.ChangedSomething);
        Assert.Equal((RecordingMoveStep.Waiting, true), (moving.Row(recording).Step, moving.Row(recording).StopAsked));
    }

    [Fact(DisplayName = "7.4 stop: a stop carried through the wait for a recording still ends the switched row without waiting for a source disk that goes away afterwards")]
    public async Task AStopCarriedThroughTheWaitStillEndsTheSwitchedRow()
    {
        Recording recording = moving.Kept(Bulk);
        moving.Asked(recording, Shelf);
        await moving.TickAsync();
        moving.Driver.Places();
        moving.Driver.StartsAgain();
        await moving.Service.StopAsync(MoveWish.EverythingOn(Bulk), CancellationToken.None);
        Recording written = moving.BeingWritten(Shelf);
        await moving.TickAsync();
        moving.Recordings.Rows.Remove(written);
        moving.Clock.Turn(PastTheRest);
        await moving.TickAsync();
        moving.Driver.Places();
        await moving.TickAsync();

        Assert.Equal((RecordingMoveStep.Switched, true), (moving.Row(recording).Step, moving.Row(recording).StopAsked));

        moving.Driver.Away.Add(Bulk.Value);
        await moving.TickAsync();

        Assert.Empty(moving.Moves.Rows);
        Assert.Equal(Shelf, recording.OutputRoot);
    }

    [Fact(DisplayName = "7.4 stop: a copy the driver renames into place after this process looked at the target and before the stop reaches it is answered with placed, so the row is not taken away and that one recording is moved to the end")]
    public async Task ACopyPlacedBetweenTheLookAndTheStopIsNotTakenAway()
    {
        Recording recording = moving.Kept(Bulk);
        moving.Asked(recording, Shelf);
        await moving.TickAsync();
        moving.Driver.PlacesJustBeforeItIsToldToStop = true;
        await moving.Service.StopAsync(MoveWish.EverythingOn(Bulk), CancellationToken.None);

        await moving.TickAsync();

        Assert.Equal((1, RecordingMoveStep.Switched), (moving.Driver.Stops, moving.Row(recording).Step));
        Assert.Equal(Shelf, recording.OutputRoot);

        await moving.TickAsync();

        Assert.Equal(RecordingMoveStep.Done, moving.Row(recording).Step);
        Assert.False(moving.Driver.Has(Bulk, recording.Id));
    }

    [Fact(DisplayName = "7.4 stop: a file of another size standing at the target under the recording's name is not left without a word either — the stop does not take the row away, the driver refuses with targetHoldsAnotherFile, the row fails and both files stay")]
    public async Task AStopDoesNotHideAnotherFileAtTheTarget()
    {
        Recording recording = moving.Kept(Bulk);
        moving.Moves.Hold(moving.Asked(recording, Shelf).Begun(moving.Now).ToBeStopped(moving.Now));
        moving.Driver.Holds(Shelf, recording.Id, Size + 1);

        await moving.TickAsync();

        Assert.Equal(MoveProblems.TargetHoldsAnotherFile, moving.Row(recording).WhyItFailed);
        Assert.Equal(Bulk, recording.OutputRoot);
        Assert.True(moving.Driver.Has(Bulk, recording.Id) && moving.Driver.Has(Shelf, recording.Id));
        Assert.Equal(0, moving.Driver.Stops);
    }

    [Fact(DisplayName = "as built: a stop the driver answers with 503 stays in force, so the row is kept until a later answer says the copy has stopped")]
    public async Task AStopAnsweredLateKeepsTheRowUntilTheCopyHasStopped()
    {
        Recording recording = moving.Kept(Bulk);
        moving.Asked(recording, Shelf);
        await moving.TickAsync();
        moving.Driver.StopAnswersLate = true;
        await moving.Service.StopAsync(MoveWish.EverythingOn(Bulk), CancellationToken.None);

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

    [Theory(DisplayName = "9.2: a stop is not left waiting for a driver that moves nothing — with one that does not declare recordingDisks the copying and switched rows told to stop are taken away, each recording stays where its row says and the driver is asked for nothing; with one that does not answer, which may still be copying, they stay")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AStopIsNotLeftWaitingForAnOlderDriver(bool older)
    {
        Recording copying = moving.Kept(Bulk);
        Recording switched = moving.Kept(Attic);
        await moving.SwitchedAsync(switched, Shelf);
        RecordingRead reading = moving.Mounts.Reads.Begin(switched.Id, Shelf);
        moving.Asked(copying, Shelf);
        await moving.TickAsync();
        reading.Dispose();
        int begunBefore = moving.Driver.Begun.Count;
        moving.Driver.DeclaresMoves = !older;
        moving.Driver.Unreachable = !older;
        await moving.Service.StopAsync(MoveWish.EverythingOn(Bulk), CancellationToken.None);
        await moving.Service.StopAsync(MoveWish.EverythingOn(Attic), CancellationToken.None);

        RecordingMoveRun run = await moving.TickAsync();
        RecordingMoveRun again = await moving.TickAsync();

        Assert.Equal(older ? 0 : 2, moving.Moves.Rows.Count);
        Assert.Equal(older ? 2 : 0, run.Removed);
        Assert.False(again.ChangedSomething);
        Assert.Equal((Bulk, Shelf), (copying.OutputRoot, switched.OutputRoot));
        Assert.True(moving.Driver.Has(Attic, switched.Id));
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

    private async Task BackToWaitingWithItsCopyInPlaceAsync(Recording recording)
    {
        moving.Asked(recording, Shelf);
        await moving.TickAsync();
        moving.Driver.Places();
        moving.Driver.StartsAgain();
        await moving.Service.StopAsync(MoveWish.EverythingOn(Bulk), CancellationToken.None);
        Recording written = moving.BeingWritten(Shelf);
        await moving.TickAsync();
        moving.Recordings.Rows.Remove(written);

        Assert.Equal((RecordingMoveStep.Waiting, true), (moving.Row(recording).Step, moving.Row(recording).StopAsked));
    }
}
