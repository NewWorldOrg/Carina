using Carina.Domain.Recordings;
using Carina.TestSupport;

namespace Carina.Domain.Tests.Unit.Recordings;

[Trait("Category", "Unit")]
public sealed class RecordingMoveDomainServiceTests
{
    private const long Gigabyte = 1_000_000_000;

    private static readonly CancellationToken Cancel = CancellationToken.None;

    private static readonly OutputRoot Bulk = new("bulk");

    private static readonly OutputRoot Shelf = new("shelf-a-0a1b2c3d");

    private static readonly OutputRoot Attic = new("attic-b-11223344");

    private static readonly DateTime Now = RecordingFactory.Now;

    private readonly HeldRecordingMoves moves = new();

    private readonly ShelvedRecordings recordings = new();

    private readonly RecordingDisposals disposals = new();

    private RecordingMoveDomainService Service => new(moves, recordings, disposals, new UnguardedWrites(), RecordingFactory.Clock);

    [Fact(DisplayName = "7.1: one recording asked for gets one waiting row that says where it leaves, where it goes, how big it is and when it was asked")]
    public async Task OneRecordingAskedForGetsOneWaitingRow()
    {
        MoveCandidate kept = Kept(Bulk, 3 * Gigabyte);

        MoveAsked asked = await Service.AskAsync(MoveWish.These([kept.Id]), Shelf, [Room(Shelf, 10 * Gigabyte)], Cancel);

        Assert.Equal(new MoveAsked(null, Shelf, 1, 0), asked);
        RecordingMove row = Assert.Single(moves.Rows);
        Assert.Equal(
            (kept.Id, Bulk, Shelf, RecordingMoveStep.Waiting, null, 3 * Gigabyte, Now, Now),
            (row.RecordingId, row.From, row.To, row.Step, row.Reason, row.Bytes, row.AskedAt, row.ChangedAt));
        Assert.Equal(1, moves.Turns);
    }

    [Fact(DisplayName = "7.1: chosen recordings may lie on different disks, and one already on the disk they go to is passed over and counted apart")]
    public async Task ChosenRecordingsLieOnDifferentDisksAndOneAlreadyThereIsPassedOver()
    {
        MoveCandidate onBulk = Kept(Bulk, Gigabyte);
        MoveCandidate onAttic = Kept(Attic, Gigabyte);
        MoveCandidate alreadyThere = Kept(Shelf, Gigabyte);

        MoveAsked asked = await Service.AskAsync(
            MoveWish.These([onBulk.Id, onAttic.Id, alreadyThere.Id]),
            Shelf,
            [Room(Shelf, 10 * Gigabyte)],
            Cancel);

        Assert.Equal(new MoveAsked(null, Shelf, 2, 1), asked);
        Assert.Equal(
            new[] { (onBulk.Id, Bulk), (onAttic.Id, Attic) }.OrderBy(row => row.Item1.Value),
            moves.Rows.Select(row => (row.RecordingId, row.From)).OrderBy(row => row.RecordingId.Value));
    }

    [Fact(DisplayName = "7.1: a whole disk asked for gets a row for every recording on it and none for a recording elsewhere")]
    public async Task AWholeDiskAskedForGetsARowForEveryRecordingOnIt()
    {
        MoveCandidate first = Kept(Bulk, Gigabyte);
        MoveCandidate second = Kept(Bulk, Gigabyte);
        Kept(Attic, Gigabyte);

        MoveAsked asked = await Service.AskAsync(MoveWish.EverythingOn(Bulk), Shelf, [Room(Shelf, 10 * Gigabyte)], Cancel);

        Assert.Equal(new MoveAsked(null, Shelf, 2, 0), asked);
        Assert.Equal(
            new[] { first.Id, second.Id }.OrderBy(id => id.Value),
            moves.Rows.Select(row => row.RecordingId).OrderBy(id => id.Value));
    }

    [Fact(DisplayName = "7.1: the same asking arriving twice writes its rows once, and the second answer says it wrote none")]
    public async Task TheSameAskingTwiceWritesItsRowsOnce()
    {
        MoveCandidate kept = Kept(Bulk, Gigabyte);
        await Service.AskAsync(MoveWish.These([kept.Id]), Shelf, [Room(Shelf, 10 * Gigabyte)], Cancel);
        RecordingMove first = Assert.Single(moves.Rows);

        MoveAsked again = await Service.AskAsync(MoveWish.These([kept.Id]), Shelf, [Room(Shelf, 10 * Gigabyte)], Cancel);

        Assert.Equal(new MoveAsked(null, Shelf, 0, 0), again);
        Assert.Same(first, Assert.Single(moves.Rows));
    }

    [Theory(DisplayName = "7.1: a recording whose last move is done or failed is asked for afresh, and the new row replaces the old one")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ARecordingWhoseLastMoveEndedIsAskedForAfresh(bool failed)
    {
        MoveCandidate kept = Kept(Bulk, Gigabyte);
        RecordingMove copying = RecordingMove.Asked(kept.Id, Bulk, Attic, Gigabyte, Now.AddHours(-1)).Begun(Now.AddHours(-1));
        moves.Hold(failed ? copying.GivenUp("copyFailed", Now.AddHours(-1)) : copying.InPlace(Now).Finished(Now));

        MoveAsked asked = await Service.AskAsync(MoveWish.These([kept.Id]), Shelf, [Room(Shelf, 10 * Gigabyte)], Cancel);

        Assert.Equal(1, asked.Total);
        RecordingMove row = Assert.Single(moves.Rows);
        Assert.Equal((RecordingMoveStep.Waiting, Shelf, Now), (row.Step, row.To, row.AskedAt));
    }

    [Fact(DisplayName = "7.2: the rows that say why recordings of a disk were not moved go when that whole disk is asked to be moved from again, also the row of a recording that is no longer on it, and those of another disk stay")]
    public async Task TheFailedRowsOfADiskGoWhenTheWholeDiskIsAskedAgain()
    {
        MoveCandidate failedBefore = Kept(Bulk, Gigabyte);
        MoveCandidate goneMeanwhile = Kept(Shelf, Gigabyte);
        MoveCandidate failedElsewhere = Kept(Attic, Gigabyte);
        moves.Hold(Failed(failedBefore, Bulk), Failed(goneMeanwhile, Bulk), Failed(failedElsewhere, Attic));

        await Service.AskAsync(MoveWish.EverythingOn(Bulk), Shelf, [Room(Shelf, 10 * Gigabyte)], Cancel);

        Assert.Equal(
            Steps((failedBefore.Id, RecordingMoveStep.Waiting), (failedElsewhere.Id, RecordingMoveStep.Failed)),
            StepsHeld());
    }

    [Fact(DisplayName = "7.2: asking for recordings by name forgets the failures of those recordings only, also of one already on the disk it is asked to, and the other failures of the same disk stay")]
    public async Task AskingForRecordingsByNameForgetsTheirFailuresOnly()
    {
        MoveCandidate asked = Kept(Bulk, Gigabyte);
        MoveCandidate alreadyThere = Kept(Shelf, Gigabyte);
        MoveCandidate failedBefore = Kept(Bulk, Gigabyte);
        moves.Hold(Failed(asked, Bulk), Failed(alreadyThere, Bulk), Failed(failedBefore, Bulk));

        MoveAsked answer = await Service.AskAsync(
            MoveWish.These([asked.Id, alreadyThere.Id]),
            Shelf,
            [Room(Shelf, 10 * Gigabyte)],
            Cancel);

        Assert.Equal(new MoveAsked(null, Shelf, 1, 1), answer);
        Assert.Equal(
            Steps((asked.Id, RecordingMoveStep.Waiting), (failedBefore.Id, RecordingMoveStep.Failed)),
            StepsHeld());
    }

    [Fact(DisplayName = "7.2: an asking that is refused forgets no failure")]
    public async Task ARefusedAskingForgetsNoFailure()
    {
        MoveCandidate failedBefore = Kept(Bulk, Gigabyte);
        moves.Hold(Failed(failedBefore, Bulk));

        MoveAsked byDisk = await Service.AskAsync(MoveWish.EverythingOn(Bulk), Shelf, [Room(Shelf, 1)], Cancel);
        MoveAsked byName = await Service.AskAsync(MoveWish.These([failedBefore.Id]), Shelf, [Room(Shelf, 1)], Cancel);

        Assert.Equal((MoveRefusal.NoRoom, MoveRefusal.NoRoom), (byDisk.Refusal, byName.Refusal));
        Assert.Equal(Steps((failedBefore.Id, RecordingMoveStep.Failed)), StepsHeld());
    }

    [Theory(DisplayName = "9.3: forgetting takes the failed rows away in the turn and says how many, of a disk or of the recordings named, and never one that waits, is copied, is switched or is done")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ForgettingTakesTheFailedRowsAwayAndNoOther(bool wholeDisk)
    {
        MoveCandidate[] kept = [.. Enumerable.Range(0, 7).Select(_ => Kept(Bulk, Gigabyte))];
        RecordingMove[] asked = [.. kept.Take(5).Select(one => RecordingMove.Asked(one.Id, Bulk, Shelf, Gigabyte, Now))];
        moves.Hold(
            asked[0],
            asked[1].Begun(Now),
            asked[2].Begun(Now).InPlace(Now),
            asked[3].Begun(Now).InPlace(Now).Finished(Now),
            asked[4].Begun(Now).ToBeStopped(Now),
            Failed(kept[5], Bulk),
            Failed(kept[6], Bulk));
        MoveCandidate elsewhere = Kept(Attic, Gigabyte);
        moves.Hold(Failed(elsewhere, Attic));
        MoveWish wish = wholeDisk ? MoveWish.EverythingOn(Bulk) : MoveWish.These([.. kept.Take(6).Select(one => one.Id)]);

        int forgotten = await Service.ForgetAsync(wish, Cancel);
        int again = await Service.ForgetAsync(wish, Cancel);

        (RecordingId, RecordingMoveStep)[] stays =
        [
            (kept[0].Id, RecordingMoveStep.Waiting),
            (kept[1].Id, RecordingMoveStep.Copying),
            (kept[2].Id, RecordingMoveStep.Switched),
            (kept[3].Id, RecordingMoveStep.Done),
            (kept[4].Id, RecordingMoveStep.Copying),
            (elsewhere.Id, RecordingMoveStep.Failed),
        ];

        Assert.Equal((wholeDisk ? 2 : 1, 0, 2), (forgotten, again, moves.Turns));
        Assert.Equal(Steps(wholeDisk ? stays : [.. stays, (kept[6].Id, RecordingMoveStep.Failed)]), StepsHeld());
    }

    [Fact(DisplayName = "9.3: a recording the ledger does not hold refuses the whole asking, and no row is written")]
    public async Task ARecordingTheLedgerDoesNotHoldRefusesTheWholeAsking()
    {
        MoveCandidate kept = Kept(Bulk, Gigabyte);

        MoveAsked asked = await Service.AskAsync(
            MoveWish.These([kept.Id, RecordingId.New()]),
            Shelf,
            [Room(Shelf, 10 * Gigabyte)],
            Cancel);

        Assert.Equal(MoveRefusal.NoSuchRecording, asked.Refusal);
        Assert.Empty(moves.Rows);
    }

    [Fact(DisplayName = "9.3: a disk that is not among those recordings may be moved to refuses the asking, and so does the disk the recordings are asked to leave")]
    public async Task ADiskThatCannotBeUsedRefusesTheAsking()
    {
        MoveCandidate kept = Kept(Bulk, Gigabyte);

        MoveAsked toAStranger = await Service.AskAsync(MoveWish.These([kept.Id]), Attic, [Room(Shelf, 10 * Gigabyte)], Cancel);
        MoveAsked toItself = await Service.AskAsync(
            MoveWish.EverythingOn(Bulk),
            Bulk,
            [Room(Bulk, 10 * Gigabyte), Room(Shelf, 10 * Gigabyte)],
            Cancel);

        Assert.Equal(MoveRefusal.CannotBeUsed, toAStranger.Refusal);
        Assert.Equal(MoveRefusal.CannotBeUsed, toItself.Refusal);
        Assert.Empty(moves.Rows);
        Assert.Equal(0, moves.Turns);
    }

    [Theory(DisplayName = "7.1: while recordings leave a disk for one target, that disk is not asked to be moved from to another, whichever step the move under way is at")]
    [InlineData(RecordingMoveStep.Waiting)]
    [InlineData(RecordingMoveStep.Copying)]
    [InlineData(RecordingMoveStep.Switched)]
    public async Task ADiskBeingMovedFromIsNotAskedForAnotherTarget(RecordingMoveStep step)
    {
        MoveCandidate leaving = Kept(Bulk, Gigabyte);
        MoveCandidate onTheSameDisk = Kept(Bulk, Gigabyte);
        MoveCandidate elsewhere = Kept(Shelf, Gigabyte);
        moves.Hold(Reached(RecordingMove.Asked(leaving.Id, Bulk, Shelf, Gigabyte, Now), step));

        MoveAsked asked = await Service.AskAsync(
            MoveWish.These([onTheSameDisk.Id, elsewhere.Id]),
            Attic,
            [Room(Attic, 10 * Gigabyte)],
            Cancel);

        Assert.Equal(MoveRefusal.AnotherTarget, asked.Refusal);
        Assert.Equal(leaving.Id, Assert.Single(moves.Rows).RecordingId);
    }

    [Fact(DisplayName = "7.1: more recordings of a disk may be asked for the target the disk is being moved to already, and a move that ended binds the disk to nothing")]
    public async Task MoreMayBeAskedForTheSameTargetAndAnEndedMoveBindsNothing()
    {
        MoveCandidate leaving = Kept(Bulk, Gigabyte);
        MoveCandidate another = Kept(Bulk, Gigabyte);
        MoveCandidate ended = Kept(Attic, Gigabyte);
        MoveCandidate besideTheEnded = Kept(Attic, Gigabyte);
        moves.Hold(
            RecordingMove.Asked(leaving.Id, Bulk, Shelf, Gigabyte, Now).Begun(Now),
            RecordingMove.Asked(ended.Id, Attic, Bulk, Gigabyte, Now).Begun(Now).InPlace(Now).Finished(Now));

        MoveAsked asked = await Service.AskAsync(
            MoveWish.These([another.Id, besideTheEnded.Id]),
            Shelf,
            [Room(Shelf, 10 * Gigabyte)],
            Cancel);

        Assert.Equal(new MoveAsked(null, Shelf, 2, 0), asked);
    }

    [Fact(DisplayName = "7.1: the asking is refused when what is asked for, what already waits to go to that disk and what the recordings being written there will still write do not fit in what is free")]
    public async Task AnAskingThatDoesNotFitIsRefused()
    {
        MoveCandidate first = Kept(Bulk, 4 * Gigabyte);
        MoveCandidate second = Kept(Bulk, 4 * Gigabyte);
        MoveCandidate waiting = Kept(Bulk, 1 * Gigabyte);
        moves.Hold(RecordingMove.Asked(waiting.Id, Bulk, Shelf, 1 * Gigabyte, Now));
        MoveTarget shelf = new(Shelf, 10 * Gigabyte, Gigabyte + 1);

        MoveAsked tooMuch = await Service.AskAsync(MoveWish.These([first.Id, second.Id]), Shelf, [shelf], Cancel);
        MoveAsked fits = await Service.AskAsync(MoveWish.These([first.Id, second.Id]), Shelf, [shelf with { StillToBeWritten = Gigabyte }], Cancel);

        Assert.Equal(MoveRefusal.NoRoom, tooMuch.Refusal);
        Assert.Equal(new MoveAsked(null, Shelf, 2, 0), fits);
    }

    [Fact(DisplayName = "7.1: a recording still being written counts as its whole window at the heaviest rate, and its row carries no size")]
    public async Task ARecordingStillBeingWrittenCountsAsItsWholeWindow()
    {
        MoveCandidate written = new(RecordingId.New(), Bulk, null, true, Now.AddMinutes(-30), Now.AddMinutes(30));
        moves.Keep(written);
        long whole = MoveWeighing.Bytes([written]);

        MoveAsked tooMuch = await Service.AskAsync(MoveWish.These([written.Id]), Shelf, [Room(Shelf, whole - 1)], Cancel);
        MoveAsked fits = await Service.AskAsync(MoveWish.These([written.Id]), Shelf, [Room(Shelf, whole)], Cancel);

        Assert.Equal(
            (long)RecordingDemand.AtTheHeaviestRate(written.WindowStart, written.WindowEnd).HeaviestBytes(written.WindowStart),
            whole);
        Assert.Equal(MoveRefusal.NoRoom, tooMuch.Refusal);
        Assert.Equal(1, fits.Total);
        Assert.Null(Assert.Single(moves.Rows).Bytes);
    }

    [Fact(DisplayName = "7.1: a recording still being written that already waits to go to a disk counts as its whole window there, so a second one asked for separately does not fit where there is room for one")]
    public async Task ARecordingStillBeingWrittenThatAlreadyWaitsCountsAsItsWholeWindow()
    {
        MoveCandidate first = new(RecordingId.New(), Bulk, null, true, Now.AddMinutes(-30), Now.AddMinutes(30));
        MoveCandidate second = new(RecordingId.New(), Bulk, null, true, Now.AddMinutes(-30), Now.AddMinutes(30));
        moves.Keep(first, second);
        long one = MoveWeighing.Bytes([first]);
        MoveTarget roomForOne = Room(Shelf, (2 * one) - 1);

        MoveAsked fits = await Service.AskAsync(MoveWish.These([first.Id]), Shelf, [roomForOne], Cancel);
        MoveAsked tooMuch = await Service.AskAsync(MoveWish.These([second.Id]), Shelf, [roomForOne], Cancel);
        MovePlan? plan = await Service.PlanAsync(MoveWish.These([second.Id]), [roomForOne], Cancel);

        Assert.Equal(1, fits.Total);
        Assert.Equal(MoveRefusal.NoRoom, tooMuch.Refusal);
        Assert.Equal([first.Id], moves.Rows.Select(row => row.RecordingId));
        Assert.Equal([new MovePlanLine(Shelf, (2 * one) - 1, 1, one, 1)], plan?.Targets);
    }

    [Fact(DisplayName = "7.1: a recording asked for while it was written and ended since counts as the size it was observed at, whichever step its move is at")]
    public async Task ARecordingThatEndedSinceItWasAskedForCountsAsItsObservedSize()
    {
        MoveCandidate written = new(RecordingId.New(), Bulk, null, true, Now.AddMinutes(-30), Now.AddMinutes(30));
        moves.Keep(written);
        await Service.AskAsync(MoveWish.These([written.Id]), Shelf, [Room(Shelf, long.MaxValue)], Cancel);
        moves.Keep(written with { Bytes = 6 * Gigabyte, InFlight = false });
        MoveCandidate next = Kept(Bulk, 4 * Gigabyte);

        MoveAsked tooMuch = await Service.AskAsync(MoveWish.These([next.Id]), Shelf, [Room(Shelf, (10 * Gigabyte) - 1)], Cancel);
        moves.Hold(moves.Rows.Single().Begun(Now));
        MoveAsked stillTooMuch = await Service.AskAsync(MoveWish.These([next.Id]), Shelf, [Room(Shelf, (10 * Gigabyte) - 1)], Cancel);
        MoveAsked fits = await Service.AskAsync(MoveWish.These([next.Id]), Shelf, [Room(Shelf, 10 * Gigabyte)], Cancel);

        Assert.Equal(MoveRefusal.NoRoom, tooMuch.Refusal);
        Assert.Equal(MoveRefusal.NoRoom, stillTooMuch.Refusal);
        Assert.Equal(new MoveAsked(null, Shelf, 1, 0), fits);
    }

    [Fact(DisplayName = "7.1: a move on its way whose size nothing says — no size on its row and no recording to weigh — is never counted as nothing, so nothing more is asked to that disk, and another disk is not held up by it")]
    public async Task AMoveWhoseSizeNothingSaysIsNeverCountedAsNothing()
    {
        moves.Hold(RecordingMove.Asked(RecordingId.New(), Bulk, Shelf, null, Now));
        MoveCandidate kept = Kept(Bulk, 1);

        MoveAsked toTheSame = await Service.AskAsync(MoveWish.These([kept.Id]), Shelf, [Room(Shelf, long.MaxValue)], Cancel);
        MovePlan? plan = await Service.PlanAsync(MoveWish.These([kept.Id]), [Room(Shelf, long.MaxValue), Room(Attic, Gigabyte)], Cancel);

        Assert.Equal(MoveRefusal.NoRoom, toTheSame.Refusal);
        Assert.True(plan?.Targets[0].ShortBytes > 0);
        Assert.Equal(0, plan?.Targets[1].ShortBytes);
    }

    [Fact(DisplayName = "7.1: a recording that ended without its file being weighed has no size, so it counts as its whole window at the heaviest rate, never as nothing, its row carries no size, and what is asked to the same disk after it is weighed against it")]
    public async Task ARecordingThatEndedUnweighedCountsAsItsWholeWindow()
    {
        MoveCandidate unweighed = new(RecordingId.New(), Bulk, null, false, Now.AddHours(-2), Now.AddHours(-1));
        moves.Keep(unweighed);
        long whole = (long)RecordingDemand.AtTheHeaviestRate(unweighed.WindowStart, unweighed.WindowEnd).HeaviestBytes(unweighed.WindowStart);
        MoveCandidate next = Kept(Bulk, Gigabyte);

        MoveAsked tooMuch = await Service.AskAsync(MoveWish.These([unweighed.Id]), Shelf, [Room(Shelf, whole - 1)], Cancel);
        MovePlan? plan = await Service.PlanAsync(MoveWish.These([unweighed.Id]), [Room(Shelf, whole - 1)], Cancel);
        MoveAsked fits = await Service.AskAsync(MoveWish.These([unweighed.Id]), Shelf, [Room(Shelf, whole)], Cancel);
        MoveAsked behindIt = await Service.AskAsync(MoveWish.These([next.Id]), Shelf, [Room(Shelf, whole + Gigabyte - 1)], Cancel);
        MoveAsked besideIt = await Service.AskAsync(MoveWish.These([next.Id]), Shelf, [Room(Shelf, whole + Gigabyte)], Cancel);

        Assert.True(whole > 0);
        Assert.Equal(MoveRefusal.NoRoom, tooMuch.Refusal);
        Assert.Equal([new MovePlanLine(Shelf, whole - 1, 1, whole, 1)], plan?.Targets);
        Assert.Equal(new MoveAsked(null, Shelf, 1, 0), fits);
        Assert.Equal(MoveRefusal.NoRoom, behindIt.Refusal);
        Assert.Equal(new MoveAsked(null, Shelf, 1, 0), besideIt);
        Assert.Null(Assert.Single(moves.Rows, row => row.RecordingId.Equals(unweighed.Id)).Bytes);
    }

    [Fact(DisplayName = "7.1: a recording asked for while it was written that ended since without its file being weighed still counts as its whole window, not as nothing")]
    public async Task ARecordingThatEndedUnweighedSinceItWasAskedForStillCountsAsItsWholeWindow()
    {
        MoveCandidate written = new(RecordingId.New(), Bulk, null, true, Now.AddMinutes(-30), Now.AddMinutes(30));
        moves.Keep(written);
        long whole = MoveWeighing.Bytes([written]);
        await Service.AskAsync(MoveWish.These([written.Id]), Shelf, [Room(Shelf, long.MaxValue)], Cancel);
        moves.Keep(written with { InFlight = false });
        MoveCandidate next = Kept(Bulk, Gigabyte);

        MoveAsked tooMuch = await Service.AskAsync(MoveWish.These([next.Id]), Shelf, [Room(Shelf, whole + Gigabyte - 1)], Cancel);
        MoveAsked fits = await Service.AskAsync(MoveWish.These([next.Id]), Shelf, [Room(Shelf, whole + Gigabyte)], Cancel);

        Assert.Equal(MoveRefusal.NoRoom, tooMuch.Refusal);
        Assert.Equal(new MoveAsked(null, Shelf, 1, 0), fits);
    }

    [Theory(DisplayName = "9.3: between one and a thousand recordings are asked for at once, each counted once however often it is named")]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(1000, true)]
    [InlineData(1001, false)]
    public void BetweenOneAndAThousandRecordingsAreAskedForAtOnce(int count, bool taken)
    {
        RecordingId[] ids = [.. Enumerable.Range(0, count).Select(_ => RecordingId.New())];

        if (!taken)
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => MoveWish.These(ids));

            return;
        }

        Assert.Equal(count, MoveWish.These([.. ids, .. ids]).Recordings.Count);
    }

    [Fact(DisplayName = "9.3: the plan says, for every disk but the one being left, how many recordings would go there, how big they are and how much is short, and writes nothing")]
    public async Task ThePlanSaysWhatWouldGoToEveryDiskAndWritesNothing()
    {
        Kept(Bulk, 4 * Gigabyte);
        Kept(Bulk, 3 * Gigabyte);

        MovePlan? plan = await Service.PlanAsync(
            MoveWish.EverythingOn(Bulk),
            [Room(Bulk, 100 * Gigabyte), Room(Shelf, 10 * Gigabyte), Room(Attic, 5 * Gigabyte)],
            Cancel);

        Assert.NotNull(plan);
        Assert.Equal(2, plan.Asked);
        Assert.Equal(
            [
                new MovePlanLine(Shelf, 10 * Gigabyte, 2, 7 * Gigabyte, 0),
                new MovePlanLine(Attic, 5 * Gigabyte, 2, 7 * Gigabyte, 2 * Gigabyte),
            ],
            plan.Targets);
        Assert.Empty(moves.Rows);
        Assert.Equal(0, moves.Turns);
    }

    [Fact(DisplayName = "9.3: the plan of chosen recordings counts, for each disk, only those not on it already, and a recording the ledger does not hold leaves no plan")]
    public async Task ThePlanOfChosenRecordingsCountsOnlyThoseNotAlreadyThere()
    {
        MoveCandidate onBulk = Kept(Bulk, 4 * Gigabyte);
        MoveCandidate onShelf = Kept(Shelf, 3 * Gigabyte);

        MovePlan? plan = await Service.PlanAsync(
            MoveWish.These([onBulk.Id, onShelf.Id]),
            [Room(Bulk, 100 * Gigabyte), Room(Shelf, 10 * Gigabyte)],
            Cancel);

        Assert.Equal(
            [
                new MovePlanLine(Bulk, 100 * Gigabyte, 1, 3 * Gigabyte, 0),
                new MovePlanLine(Shelf, 10 * Gigabyte, 1, 4 * Gigabyte, 0),
            ],
            plan?.Targets);
        Assert.Null(await Service.PlanAsync(MoveWish.These([RecordingId.New()]), [Room(Shelf, Gigabyte)], Cancel));
    }

    [Fact(DisplayName = "7.4: stopping the moves of a disk takes its waiting rows away, tells the one being copied and the one switched to stop, and leaves another disk's rows and the ended ones alone")]
    public async Task StoppingTakesTheWaitingRowsAwayAndTellsTheRestToStop()
    {
        RecordingMove waiting = RecordingMove.Asked(Kept(Bulk, Gigabyte).Id, Bulk, Shelf, Gigabyte, Now);
        RecordingMove copying = RecordingMove.Asked(Kept(Bulk, Gigabyte).Id, Bulk, Shelf, Gigabyte, Now).Begun(Now);
        RecordingMove switched = RecordingMove.Asked(Kept(Shelf, Gigabyte).Id, Bulk, Shelf, Gigabyte, Now).Begun(Now).InPlace(Now);
        RecordingMove done = RecordingMove.Asked(Kept(Shelf, Gigabyte).Id, Bulk, Shelf, Gigabyte, Now).Begun(Now).InPlace(Now).Finished(Now);
        RecordingMove elsewhere = RecordingMove.Asked(Kept(Attic, Gigabyte).Id, Attic, Shelf, Gigabyte, Now);
        moves.Hold(waiting, copying, switched, done, elsewhere);

        int stopped = await Service.StopAsync(MoveWish.EverythingOn(Bulk), Cancel);

        Assert.Equal(3, stopped);
        Assert.Equal(
            new[]
            {
                (copying.RecordingId, RecordingMoveStep.Copying, true),
                (switched.RecordingId, RecordingMoveStep.Switched, true),
                (done.RecordingId, RecordingMoveStep.Done, false),
                (elsewhere.RecordingId, RecordingMoveStep.Waiting, false),
            }.OrderBy(row => row.Item1.Value),
            moves.Rows.Select(row => (row.RecordingId, row.Step, row.StopAsked)).OrderBy(row => row.RecordingId.Value));
    }

    [Fact(DisplayName = "9.3: stopping the recordings named stops those only — the one that waits goes, the ones copied and switched are told to stop — and the other moves of the same disk go on")]
    public async Task StoppingTheRecordingsNamedStopsThoseOnly()
    {
        RecordingMove[] asked = [.. Enumerable.Range(0, 6).Select(_ => RecordingMove.Asked(Kept(Bulk, Gigabyte).Id, Bulk, Shelf, Gigabyte, Now))];
        RecordingMove failed = asked[5].GivenUp("copyFailed", Now);
        moves.Hold(asked[0], asked[1].Begun(Now), asked[2].Begun(Now).InPlace(Now), asked[3], asked[4].Begun(Now), failed);

        int stopped = await Service.StopAsync(
            MoveWish.These([asked[0].RecordingId, asked[1].RecordingId, asked[2].RecordingId, failed.RecordingId, RecordingId.New()]),
            Cancel);

        Assert.Equal(3, stopped);
        Assert.Equal(
            new[]
            {
                (asked[1].RecordingId, RecordingMoveStep.Copying, true),
                (asked[2].RecordingId, RecordingMoveStep.Switched, true),
                (asked[3].RecordingId, RecordingMoveStep.Waiting, false),
                (asked[4].RecordingId, RecordingMoveStep.Copying, false),
                (failed.RecordingId, RecordingMoveStep.Failed, false),
            }.OrderBy(row => row.Item1.Value),
            moves.Rows.Select(row => (row.RecordingId, row.Step, row.StopAsked)).OrderBy(row => row.RecordingId.Value));
    }

    [Fact(DisplayName = "7.4: the same stop arriving twice changes nothing the second time")]
    public async Task TheSameStopTwiceChangesNothingTheSecondTime()
    {
        moves.Hold(RecordingMove.Asked(Kept(Bulk, Gigabyte).Id, Bulk, Shelf, Gigabyte, Now).Begun(Now));
        await Service.StopAsync(MoveWish.EverythingOn(Bulk), Cancel);
        RecordingMove told = Assert.Single(moves.Rows);

        Assert.Equal(0, await Service.StopAsync(MoveWish.EverythingOn(Bulk), Cancel));
        Assert.Same(told, Assert.Single(moves.Rows));
    }

    [Fact(DisplayName = "7.4: a stop arriving again at a move that was put back to wait with its stop changes nothing, so the copy it left in place is not forgotten")]
    public async Task AStopAgainLeavesAMovePutBackWithItsStopAlone()
    {
        RecordingMove putBack = RecordingMove.Asked(Kept(Bulk, Gigabyte).Id, Bulk, Shelf, Gigabyte, Now).Begun(Now).ToBeStopped(Now).PutBack(Now);
        moves.Hold(putBack);

        Assert.Equal(0, await Service.StopAsync(MoveWish.EverythingOn(Bulk), Cancel));
        Assert.Same(putBack, Assert.Single(moves.Rows));
    }

    [Fact(DisplayName = "7.2 step 5: the row becomes switched and the recording's row names the disk it was copied to, in one write")]
    public async Task TheRowIsSwitchedAndTheRecordingNamesItsNewDiskTogether()
    {
        Recording recording = Ended();
        RecordingMove copying = RecordingMove.Asked(recording.Id, Bulk, Shelf, Gigabyte, Now).Begun(Now);
        moves.Hold(copying);

        Assert.True(await Service.SwitchAsync(copying, Cancel));

        Assert.Equal(Shelf, recording.OutputRoot);
        Assert.Equal([(recording.Id, Shelf)], recordings.Saved);
        Assert.Equal(RecordingMoveStep.Switched, Assert.Single(moves.Rows).Step);
    }

    [Fact(DisplayName = "7.2 step 5: a stop asked while the copy was placed is carried over to the switched row")]
    public async Task AStopAskedIsCarriedOverToTheSwitchedRow()
    {
        Recording recording = Ended();
        RecordingMove told = RecordingMove.Asked(recording.Id, Bulk, Shelf, Gigabyte, Now).Begun(Now).ToBeStopped(Now);
        moves.Hold(told);

        Assert.True(await Service.SwitchAsync(told, Cancel));

        RecordingMove row = Assert.Single(moves.Rows);
        Assert.Equal((RecordingMoveStep.Switched, true), (row.Step, row.StopAsked));
    }

    [Fact(DisplayName = "7.2 step 5: a row another wrote since it was read is not switched, and the recording stays on the disk it is on")]
    public async Task ARowWrittenSinceItWasReadIsNotSwitched()
    {
        Recording recording = Ended();
        RecordingMove copying = RecordingMove.Asked(recording.Id, Bulk, Shelf, Gigabyte, Now).Begun(Now);
        moves.Hold(copying.ToBeStopped(Now));

        Assert.False(await Service.SwitchAsync(copying, Cancel));

        Assert.Equal(Bulk, recording.OutputRoot);
        Assert.Empty(recordings.Saved);
        Assert.Equal(RecordingMoveStep.Copying, Assert.Single(moves.Rows).Step);
    }

    [Fact(DisplayName = "7.2 step 5: the same switch arriving twice moves the recording once and fails nothing")]
    public async Task TheSameSwitchTwiceMovesTheRecordingOnce()
    {
        Recording recording = Ended();
        RecordingMove copying = RecordingMove.Asked(recording.Id, Bulk, Shelf, Gigabyte, Now).Begun(Now);
        moves.Hold(copying);
        await Service.SwitchAsync(copying, Cancel);

        Assert.False(await Service.SwitchAsync(copying, Cancel));

        Assert.Single(recordings.Saved);
        Assert.Equal(RecordingMoveStep.Switched, Assert.Single(moves.Rows).Step);
    }

    [Fact(DisplayName = "7.3: a recording that is on neither disk the row names is a case the table does not have, so the row fails and the recording is left as it is")]
    public async Task ARecordingOnNeitherDiskFailsTheRow()
    {
        Recording recording = Ended();
        RecordingMove copying = RecordingMove.Asked(recording.Id, Attic, Shelf, Gigabyte, Now).Begun(Now);
        moves.Hold(copying);

        Assert.False(await Service.SwitchAsync(copying, Cancel));

        Assert.Equal(Bulk, recording.OutputRoot);
        Assert.Empty(recordings.Saved);
        Assert.Equal(RecordingMoveDomainService.NotWhereTheMoveLeftIt, Assert.Single(moves.Rows).WhyItFailed);
    }

    [Theory(DisplayName = "7.3: a switched recording whose file on the new disk is lost is read from the old disk again, and its row says why or goes, as asked")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ASwitchedRecordingIsSwitchedBack(bool keepWhy)
    {
        Recording recording = Ended();
        RecordingMove copying = RecordingMove.Asked(recording.Id, Bulk, Shelf, Gigabyte, Now).Begun(Now);
        moves.Hold(copying);
        await Service.SwitchAsync(copying, Cancel);
        RecordingMove switched = Assert.Single(moves.Rows);

        Assert.True(await Service.SwitchBackAsync(switched, keepWhy, Cancel));

        Assert.Equal(Bulk, recording.OutputRoot);
        Assert.Equal([(recording.Id, Shelf), (recording.Id, Bulk)], recordings.Saved);
        Assert.Equal(
            keepWhy ? [RecordingMoveDomainService.TargetLost] : [],
            moves.Rows.Select(row => row.WhyItFailed));
    }

    [Fact(DisplayName = "7.3: the same switch back arriving twice writes nothing the second time, and only a switched row is switched back")]
    public async Task TheSameSwitchBackTwiceWritesNothingTheSecondTime()
    {
        Recording recording = Ended();
        RecordingMove copying = RecordingMove.Asked(recording.Id, Bulk, Shelf, Gigabyte, Now).Begun(Now);
        moves.Hold(copying);
        await Service.SwitchAsync(copying, Cancel);
        RecordingMove switched = Assert.Single(moves.Rows);
        await Service.SwitchBackAsync(switched, keepWhy: true, Cancel);

        Assert.False(await Service.SwitchBackAsync(switched, keepWhy: true, Cancel));
        Assert.Equal(2, recordings.Saved.Count);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Service.SwitchBackAsync(copying, keepWhy: true, Cancel));
    }

    [Theory(DisplayName = "1.5: a recording being thrown away refuses the asking that names it and the asking for its whole disk, and no row is written")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ARecordingBeingThrownAwayRefusesTheAsking(bool wholeDisk)
    {
        MoveCandidate thrown = Kept(Bulk, Gigabyte);
        Kept(Bulk, Gigabyte);
        using IDisposable? held = disposals.Begin(thrown.Id);

        MoveAsked asked = await Service.AskAsync(
            wholeDisk ? MoveWish.EverythingOn(Bulk) : MoveWish.These([thrown.Id]),
            Shelf,
            [Room(Shelf, 10 * Gigabyte)],
            Cancel);

        Assert.Equal(MoveRefusal.BeingThrownAway, asked.Refusal);
        Assert.Empty(moves.Rows);
    }

    [Fact(DisplayName = "1.5: a recording being thrown away that is on the disk asked for already gets no row, so it refuses nothing")]
    public async Task ARecordingBeingThrownAwayThatWouldGetNoRowRefusesNothing()
    {
        MoveCandidate thrown = Kept(Shelf, Gigabyte);
        MoveCandidate beside = Kept(Bulk, Gigabyte);
        using IDisposable? held = disposals.Begin(thrown.Id);

        MoveAsked asked = await Service.AskAsync(MoveWish.These([thrown.Id, beside.Id]), Shelf, [Room(Shelf, 10 * Gigabyte)], Cancel);

        Assert.Equal(new MoveAsked(null, Shelf, 1, 1), asked);
    }

    [Fact(DisplayName = "7.2 step 1: a waiting row becomes copying in the turn, and the row handed back is the one that was written")]
    public async Task AWaitingRowBecomesCopyingInTheTurn()
    {
        Recording recording = Ended();
        RecordingMove waiting = RecordingMove.Asked(recording.Id, Bulk, Shelf, Gigabyte, Now);
        moves.Hold(waiting);

        RecordingMove? copying = await Service.BeginAsync(waiting, Cancel);

        Assert.Equal(RecordingMoveStep.Copying, copying?.Step);
        Assert.Equal(RecordingMoveStep.Copying, Assert.Single(moves.Rows).Step);
        Assert.Equal(1, moves.Turns);
    }

    [Fact(DisplayName = "1.5: the copy of a recording being thrown away is not begun, and its row waits on")]
    public async Task TheCopyOfARecordingBeingThrownAwayIsNotBegun()
    {
        Recording recording = Ended();
        RecordingMove waiting = RecordingMove.Asked(recording.Id, Bulk, Shelf, Gigabyte, Now);
        moves.Hold(waiting);
        using IDisposable? held = disposals.Begin(recording.Id);

        Assert.Null(await Service.BeginAsync(waiting, Cancel));

        Assert.Equal(RecordingMoveStep.Waiting, Assert.Single(moves.Rows).Step);
        Assert.Equal(1, moves.Turns);
    }

    [Fact(DisplayName = "7.2 step 1: a waiting row that was taken away since it was read is not begun")]
    public async Task ARowTakenAwaySinceItWasReadIsNotBegun()
    {
        Recording recording = Ended();
        RecordingMove waiting = RecordingMove.Asked(recording.Id, Bulk, Shelf, Gigabyte, Now);

        Assert.Null(await Service.BeginAsync(waiting, Cancel));

        Assert.Empty(moves.Rows);
    }

    [Theory(DisplayName = "7.2 step 1: the copy of a recording the ledger no longer holds, that is still being written or that is not on the disk its row names is not begun")]
    [InlineData("gone")]
    [InlineData("written")]
    [InlineData("elsewhere")]
    public async Task TheCopyOfARecordingThatIsNotWhereItsRowSaysIsNotBegun(string how)
    {
        Recording recording = how is "written" ? Written() : Ended();
        RecordingMove waiting = RecordingMove.Asked(recording.Id, how is "elsewhere" ? Attic : Bulk, Shelf, Gigabyte, Now);
        moves.Hold(waiting);

        if (how is "gone")
        {
            recordings.Rows.Clear();
        }

        Assert.Null(await Service.BeginAsync(waiting, Cancel));

        Assert.Equal(RecordingMoveStep.Waiting, Assert.Single(moves.Rows).Step);
    }

    [Fact(DisplayName = "1.5: the switch is made in the turn")]
    public async Task TheSwitchIsMadeInTheTurn()
    {
        Recording recording = Ended();
        RecordingMove copying = RecordingMove.Asked(recording.Id, Bulk, Shelf, Gigabyte, Now).Begun(Now);
        moves.Hold(copying);

        await Service.SwitchAsync(copying, Cancel);

        Assert.Equal(1, moves.Turns);
    }

    [Fact(DisplayName = "1.5: the row of a recording being thrown away is not switched, and the recording stays on the disk it is on")]
    public async Task TheRowOfARecordingBeingThrownAwayIsNotSwitched()
    {
        Recording recording = Ended();
        RecordingMove copying = RecordingMove.Asked(recording.Id, Bulk, Shelf, Gigabyte, Now).Begun(Now);
        moves.Hold(copying);
        using IDisposable? held = disposals.Begin(recording.Id);

        Assert.False(await Service.SwitchAsync(copying, Cancel));

        Assert.Equal(Bulk, recording.OutputRoot);
        Assert.Empty(recordings.Saved);
        Assert.Equal(RecordingMoveStep.Copying, Assert.Single(moves.Rows).Step);
    }

    [Fact(DisplayName = "1.5: the switch back is made in the turn, and the row of a recording being thrown away is not switched back")]
    public async Task TheSwitchBackIsMadeInTheTurnAndNotWhileTheRecordingIsThrownAway()
    {
        Recording recording = Ended();
        RecordingMove copying = RecordingMove.Asked(recording.Id, Bulk, Shelf, Gigabyte, Now).Begun(Now);
        moves.Hold(copying);
        await Service.SwitchAsync(copying, Cancel);
        RecordingMove switched = Assert.Single(moves.Rows);
        int before = moves.Turns;

        using (disposals.Begin(recording.Id))
        {
            Assert.False(await Service.SwitchBackAsync(switched, keepWhy: true, Cancel));
        }

        Assert.Equal(Shelf, recording.OutputRoot);
        Assert.Equal(RecordingMoveStep.Switched, Assert.Single(moves.Rows).Step);
        Assert.True(await Service.SwitchBackAsync(switched, keepWhy: true, Cancel));
        Assert.Equal(before + 2, moves.Turns);
    }

    private MoveCandidate Kept(OutputRoot disk, long bytes)
    {
        MoveCandidate kept = new(RecordingId.New(), disk, bytes, false, Now.AddHours(-2), Now.AddHours(-1));
        moves.Keep(kept);

        return kept;
    }

    private Recording Ended()
    {
        Recording recording = RecordingFactory.Started();
        recording.Note(RecordingFactory.Fault());
        recording.Settle(RecordingOutcome.Truncated, Gigabyte, Now);
        recordings.Rows.Add(recording);
        moves.Keep(new MoveCandidate(recording.Id, recording.OutputRoot, Gigabyte, false, Now.AddHours(-2), Now.AddHours(-1)));

        return recording;
    }

    private Recording Written()
    {
        Recording recording = RecordingFactory.Started();
        recordings.Rows.Add(recording);
        moves.Keep(new MoveCandidate(recording.Id, recording.OutputRoot, null, true, Now.AddMinutes(-30), Now.AddMinutes(30)));

        return recording;
    }

    private static MoveTarget Room(OutputRoot disk, long free) => new(disk, free, Int128.Zero);

    private static RecordingMove Failed(MoveCandidate recording, OutputRoot from)
        => RecordingMove.Asked(recording.Id, from, from.Equals(Bulk) ? Shelf : Bulk, Gigabyte, Now).Begun(Now).GivenUp("copyFailed", Now);

    private (RecordingId Id, RecordingMoveStep Step)[] StepsHeld() => Steps([.. moves.Rows.Select(row => (row.RecordingId, row.Step))]);

    private static (RecordingId Id, RecordingMoveStep Step)[] Steps(params (RecordingId Id, RecordingMoveStep Step)[] rows)
        => [.. rows.OrderBy(row => row.Id.Value)];

    private static RecordingMove Reached(RecordingMove waiting, RecordingMoveStep step)
        => step switch
        {
            RecordingMoveStep.Waiting => waiting,
            RecordingMoveStep.Copying => waiting.Begun(Now),
            _ => waiting.Begun(Now).InPlace(Now),
        };
}
