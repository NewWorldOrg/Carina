using Carina.Domain.Driver;
using Carina.Domain.Encodings;
using Carina.Domain.Integrity;
using Carina.Domain.Recordings;
using Carina.Domain.Reservations;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

using Puppis.Contracts;

namespace Carina.Infrastructure.Recordings;

public sealed record RecordingMoveRun(int Begun, int Switched, int Finished, int PutBack, int Failed, int Removed)
{
    public static readonly RecordingMoveRun Idle = new(0, 0, 0, 0, 0, 0);

    public int PutBackAtOnce { get; init; }

    public bool ChangedSomething
        => this with { Begun = Begun - PutBackAtOnce, PutBack = PutBack - PutBackAtOnce, PutBackAtOnce = 0 } != Idle;
}

public sealed class RecordingMoveRound(
    IRecordingMoveRepository moves,
    RecordingMoveDomainService service,
    IRecordingMoveDriver driver,
    IRecordingRepository recordings,
    IReservationRecordingContract reservations,
    IRecordingEncodes encodes,
    RecordingSources sources,
    DisksInSight inSight,
    IIntegrityCheckWatch checks,
    RecordingMoveMemory memory,
    RecordingMoveSettings settings,
    TimeProvider clock,
    ILogger<RecordingMoveRound> logger)
{
    public static readonly TimeSpan WaitForEitherDisk = TimeSpan.FromMinutes(1);

    private RecordingMoveRun run = RecordingMoveRun.Idle;

    private IReadOnlySet<OutputRoot>? rootsInSight;

    public async Task<RecordingMoveRun> RunAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<RecordingMove> rows = await moves.ListAsync(cancellationToken);
        RecordingMove[] underWay = [.. rows.Where(row => row.IsUnderWay)];

        memory.KeepOnly(underWay);
        await TidyAsync(rows, cancellationToken);

        if (underWay.Length is 0)
        {
            return run;
        }

        DriverCall<IReadOnlyList<RecordingMoveDto>> heard = await driver.GetMovesAsync(cancellationToken);

        if (!heard.TryGetValue(out _))
        {
            await EndWhatADriverThatMovesNothingWasToldToStopAsync(underWay, heard, cancellationToken);

            return run;
        }

        MoveSurroundings around = await LookAroundAsync(cancellationToken);

        foreach (RecordingMove switched in underWay.Where(row => row.Step is RecordingMoveStep.Switched))
        {
            await UndisturbedAsync(() => FinishAsync(switched, around, cancellationToken), switched);
        }

        foreach (RecordingMove copying in underWay.Where(row => row.Step is RecordingMoveStep.Copying))
        {
            await UndisturbedAsync(() => FollowAsync(copying, heard, around, cancellationToken), copying);
        }

        foreach (RecordingMove stopped in underWay.Where(row => row is { Step: RecordingMoveStep.Waiting, StopAsked: true }))
        {
            await UndisturbedAsync(() => EndWithoutANewCopyAsync(stopped, cancellationToken), stopped);
        }

        await BeginNextAsync(around, cancellationToken);

        return run;
    }

    private async Task TidyAsync(IReadOnlyList<RecordingMove> rows, CancellationToken cancellationToken)
    {
        HashSet<OutputRoot> stillLeaving = [.. rows.Where(row => row.IsUnderWay).Select(row => row.From)];

        foreach (OutputRoot left in rows.Where(row => row.Step is RecordingMoveStep.Done).Select(row => row.From).Distinct())
        {
            if (!stillLeaving.Contains(left))
            {
                await moves.ForgetAsync(left, RecordingMoveStep.Done, cancellationToken);
            }
        }
    }

    private async Task EndWhatADriverThatMovesNothingWasToldToStopAsync(
        RecordingMove[] underWay,
        DriverCall<IReadOnlyList<RecordingMoveDto>> heard,
        CancellationToken cancellationToken)
    {
        if (!MoveReadings.SaysTheDriverMovesNothing(heard))
        {
            return;
        }

        foreach (RecordingMove stopped in underWay.Where(row => row.StopAsked))
        {
            await UndisturbedAsync(() => EndedUnfinishedAsync(stopped, cancellationToken), stopped);
        }
    }

    private async Task EndedUnfinishedAsync(RecordingMove stopped, CancellationToken cancellationToken)
    {
        if (!await RemovedAsync(stopped, cancellationToken))
        {
            return;
        }

        logger.LogWarning(
            "The move of recording {Recording} from {From} to {To} was told to stop at '{Step}' and this driver moves "
            + "nothing, so the move ends here: the recording stays where its row says, and a file the move left on the "
            + "other disk is listed by the ledger check.",
            stopped.RecordingId.Wire,
            stopped.From.Value,
            stopped.To.Value,
            RecordingMoveSteps.Word(stopped.Step));
    }

    private async Task<MoveSurroundings> LookAroundAsync(CancellationToken cancellationToken)
    {
        DateTime now = Now();
        IReadOnlyList<Recording> inFlight = await recordings.ListInFlightAsync(cancellationToken);
        IReadOnlyList<RecordingTick> due = await reservations.DueAtAsync(now, settings.ClearOfAStart, cancellationToken);

        return MoveSurroundings.Of(inFlight, due, now, settings.ClearOfAStart) with { CheckIsRunning = checks.IsRunning };
    }

    private async Task UndisturbedAsync(Func<Task> step, RecordingMove row)
    {
        try
        {
            await step();
        }
        catch (DbUpdateConcurrencyException)
        {
            logger.LogDebug(
                "The row of recording {Recording} was written by another while its move stepped on; the next round steps again.",
                row.RecordingId.Wire);
        }
    }

    private async Task FinishAsync(RecordingMove switched, MoveSurroundings around, CancellationToken cancellationToken)
    {
        RecordingId id = switched.RecordingId;

        if (around.HoldOn(switched, isUsed: false) is not null)
        {
            return;
        }

        if (sources.Reads.IsBeingRead(id) || await encodes.AnyUnderWayAsync(id, cancellationToken))
        {
            await StopWhileItIsUsedAsync(switched, cancellationToken);

            return;
        }

        SourceReading reading = MoveReadings.OfTheSource(
            await driver.EraseMoveSourceAsync(id.Wire, switched.From.Value, switched.To.Value, cancellationToken));

        memory.HeardOfTheOldFile(id, reading);

        switch (reading.Standing)
        {
            case SourceStanding.Gone:
                await FinishedAsync(switched, cancellationToken);

                break;
            case SourceStanding.TargetLost:
                await SwitchedBackAsync(switched, keepWhy: true, cancellationToken);

                break;
            case SourceStanding.Failed:
                await GivenUpAsync(switched, reading.Reason ?? MoveStates.Failed, cancellationToken);

                break;
            case SourceStanding.DiskAway when switched.StopAsked:
                await StopWaitingForADiskAsync(switched, targetIsSeen: true, cancellationToken);

                break;
            case SourceStanding.Later when switched.StopAsked && MoveReadings.TheOldFileStays(reading):
                await LeaveWhereItsFileIsAsync(switched, cancellationToken);

                break;
            default:
                break;
        }
    }

    private async Task FinishedAsync(RecordingMove switched, CancellationToken cancellationToken)
    {
        if (!await moves.StepAsync(switched, switched.Finished(Now()), cancellationToken))
        {
            return;
        }

        run = run with { Finished = run.Finished + 1 };
        logger.LogInformation(
            "Recording {Recording} is on {To} now, and its file on {From} is gone.",
            switched.RecordingId.Wire,
            switched.To.Value,
            switched.From.Value);
    }

    private async Task SwitchedBackAsync(RecordingMove switched, bool keepWhy, CancellationToken cancellationToken)
    {
        if (!await service.SwitchBackAsync(switched, keepWhy, cancellationToken))
        {
            return;
        }

        sources.Reads.Moved(switched.RecordingId, switched.To, switched.From);
        run = keepWhy ? run with { Failed = run.Failed + 1 } : run with { Removed = run.Removed + 1 };
        logger.LogWarning(
            "Recording {Recording} is read from {From} again, because its file on {To} is not there to be read.",
            switched.RecordingId.Wire,
            switched.From.Value,
            switched.To.Value);
    }

    private async Task StopWhileItIsUsedAsync(RecordingMove switched, CancellationToken cancellationToken)
    {
        if (!switched.StopAsked)
        {
            return;
        }

        RecordingSource placed = await sources.FindAsync(switched.To, FileOf(switched), cancellationToken);

        if (placed.Standing is RecordingSourceStanding.Found)
        {
            memory.FoundADisk(switched.RecordingId);

            return;
        }

        bool targetIsSeen = placed.Standing is RecordingSourceStanding.NotThere;

        await StopWaitingForADiskAsync(switched, targetIsSeen, cancellationToken);
    }

    private async Task StopWaitingForADiskAsync(
        RecordingMove switched,
        bool targetIsSeen,
        CancellationToken cancellationToken)
    {
        DriverCall<IReadOnlyList<StorageRootDto>> answer = await driver.GetStorageAsync(cancellationToken);

        if (!answer.TryGetValue(out IReadOnlyList<StorageRootDto>? roots))
        {
            return;
        }

        bool sourceIsThere = MoveSurroundings.IsThere(roots, switched.From);
        bool targetIsMeasured = MoveSurroundings.IsThere(roots, switched.To);

        if (!sourceIsThere && !targetIsMeasured)
        {
            await StopWaitingForEitherDiskAsync(switched, cancellationToken);

            return;
        }

        memory.FoundADisk(switched.RecordingId);

        bool targetIsThere = targetIsSeen && targetIsMeasured;

        if (!sourceIsThere && targetIsThere)
        {
            await LeaveWhereItsFileIsAsync(switched, cancellationToken);
        }

        if (sourceIsThere && !targetIsThere)
        {
            await PutBackWhereItsFileStillIsAsync(switched, cancellationToken);
        }
    }

    private async Task StopWaitingForEitherDiskAsync(RecordingMove switched, CancellationToken cancellationToken)
    {
        if (memory.WithoutEitherDiskFor(switched.RecordingId, clock.GetUtcNow()) >= WaitForEitherDisk)
        {
            await StoppedWithoutWaitingForADiskAsync(switched, cancellationToken);
        }
    }

    private async Task LeaveWhereItsFileIsAsync(RecordingMove switched, CancellationToken cancellationToken)
    {
        RecordingSource placed = await sources.FindAsync(switched.To, FileOf(switched), cancellationToken);

        if (placed.Standing is RecordingSourceStanding.Found)
        {
            await StoppedWithoutWaitingForADiskAsync(switched, cancellationToken);
        }

        if (placed is { Standing: RecordingSourceStanding.NotThere, DiskIsConfirmed: true })
        {
            await SwitchedBackAsync(switched, keepWhy: true, cancellationToken);
        }

        if (placed is { Standing: RecordingSourceStanding.NotThere, DiskIsConfirmed: false })
        {
            await GivenUpAsync(switched, MoveProblems.TargetNotInPlace, cancellationToken);
        }
    }

    private async Task PutBackWhereItsFileStillIsAsync(RecordingMove switched, CancellationToken cancellationToken)
    {
        RecordingSource left = await sources.FindAsync(switched.From, FileOf(switched), cancellationToken);

        if (left.Standing is RecordingSourceStanding.Found)
        {
            await SwitchedBackAsync(switched, keepWhy: false, cancellationToken);
        }

        if (left.Standing is RecordingSourceStanding.NotThere)
        {
            await GivenUpAsync(switched, MoveProblems.SourceMissing, cancellationToken);
        }
    }

    private async Task FollowAsync(
        RecordingMove copying,
        DriverCall<IReadOnlyList<RecordingMoveDto>> heard,
        MoveSurroundings around,
        CancellationToken cancellationToken)
    {
        bool toBeThrownAway = copying.StopAsked && !await StandsAtItsTargetAsync(copying, cancellationToken);
        MoveHold? hold = around.HoldOn(copying, isUsed: false);

        if (toBeThrownAway || hold is not null)
        {
            await StopAsync(copying, toBeThrownAway ? null : hold, cancellationToken);

            return;
        }

        CopyReading reading = memory.WasAsked(copying)
            ? MoveReadings.OfTheList(copying, heard)
            : new CopyReading(CopyStanding.Unheard, null);

        if (reading.Standing is CopyStanding.Unheard)
        {
            reading = await AskAsync(copying, cancellationToken);
        }

        await ApplyAsync(copying, reading, cancellationToken);
    }

    private async Task<bool> StandsAtItsTargetAsync(RecordingMove row, CancellationToken cancellationToken)
        => (await sources.FindAsync(row.To, FileOf(row), cancellationToken)).Standing is RecordingSourceStanding.Found;

    private async Task StopAsync(RecordingMove copying, MoveHold? madeWayFor, CancellationToken cancellationToken)
    {
        CopyReading reading = MoveReadings.OfTheList(copying, await driver.StopMovesAsync(cancellationToken));

        if (reading.Standing is CopyStanding.Unanswered or CopyStanding.UnderWay)
        {
            return;
        }

        if (reading.Standing is CopyStanding.Placed)
        {
            await ApplyAsync(copying, reading, cancellationToken);

            return;
        }

        if (madeWayFor is not { } why)
        {
            await RemovedAsync(copying, cancellationToken);

            return;
        }

        if (memory.WasAsked(copying) && reading.Standing is CopyStanding.Failed or CopyStanding.OutOfRoom)
        {
            await ApplyAsync(copying, reading, cancellationToken);

            return;
        }

        await PutBackAsync(copying, why, cancellationToken);
    }

    private async Task<bool> RemovedAsync(RecordingMove stopped, CancellationToken cancellationToken)
    {
        if (!await moves.RemoveAsync(stopped, cancellationToken))
        {
            return false;
        }

        memory.MovedOn(stopped.RecordingId);
        run = run with { Removed = run.Removed + 1 };

        return true;
    }

    private async Task EndWithoutANewCopyAsync(RecordingMove stopped, CancellationToken cancellationToken)
    {
        if (!await StandsAtItsTargetAsync(stopped, cancellationToken))
        {
            await RemovedAsync(stopped, cancellationToken);

            return;
        }

        if (await encodes.AnyUnderWayAsync(stopped.RecordingId, cancellationToken)
            && await IsOutOfReachAtItsSourceAsync(stopped, cancellationToken))
        {
            await StoppedWithoutWaitingForADiskAsync(stopped, cancellationToken);
        }
    }

    private async Task<bool> IsOutOfReachAtItsSourceAsync(RecordingMove row, CancellationToken cancellationToken)
        => (await sources.FindAsync(row.From, FileOf(row), cancellationToken)).Standing is RecordingSourceStanding.OutOfReach;

    private async Task StoppedWithoutWaitingForADiskAsync(RecordingMove stopped, CancellationToken cancellationToken)
    {
        if (!await RemovedAsync(stopped, cancellationToken))
        {
            return;
        }

        logger.LogWarning(
            "The move of recording {Recording} from {From} to {To} was told to stop and does not wait for a disk that is "
            + "away or keeps its file: the recording stays where its row says, and a file the move left on the other disk "
            + "is listed by the ledger check.",
            stopped.RecordingId.Wire,
            stopped.From.Value,
            stopped.To.Value);
    }

    private async Task<CopyReading> AskAsync(RecordingMove copying, CancellationToken cancellationToken)
    {
        CopyReading reading = MoveReadings.OfAStart(await driver.BeginMoveAsync(
            new RecordingMoveRequest
            {
                RecordingId = copying.RecordingId.Wire,
                From = copying.From.Value,
                To = copying.To.Value,
            },
            cancellationToken));

        if (reading.Standing is not CopyStanding.Unanswered)
        {
            memory.Asked(copying);
        }

        return reading;
    }

    private async Task ApplyAsync(RecordingMove copying, CopyReading reading, CancellationToken cancellationToken)
    {
        switch (reading.Standing)
        {
            case CopyStanding.Placed:
                await SwitchedAsync(copying, cancellationToken);

                break;
            case CopyStanding.ToWait when copying.StopAsked && MoveReadings.ADiskIsAway(reading):
                await StoppedWithoutWaitingForADiskAsync(copying, cancellationToken);

                break;
            case CopyStanding.ToWait:
                await TurnedAwayAsync(copying, reading, cancellationToken);

                break;
            case CopyStanding.Failed:
                await GivenUpAsync(copying, reading.Reason ?? MoveStates.Failed, cancellationToken);

                break;
            case CopyStanding.OutOfRoom:
                await OutOfRoomAsync(copying, cancellationToken);

                break;
            case CopyStanding.UnderWay:
                memory.TookACopy(copying);

                break;
            default:
                break;
        }
    }

    private async Task SwitchedAsync(RecordingMove copying, CancellationToken cancellationToken)
    {
        if (!await service.SwitchAsync(copying, cancellationToken))
        {
            return;
        }

        sources.Reads.Moved(copying.RecordingId, copying.From, copying.To);
        memory.TookACopy(copying);
        memory.MovedOn(copying.RecordingId);
        run = run with { Switched = run.Switched + 1 };
    }

    private async Task TurnedAwayAsync(RecordingMove copying, CopyReading reading, CancellationToken cancellationToken)
    {
        MoveHold why = MoveReadings.WhatHoldsIt(reading);

        if (MoveReadings.ADiskTurnedItAway(reading))
        {
            memory.TurnedAway(copying, why, clock.GetUtcNow());
        }

        await PutBackAsync(copying, why, cancellationToken);
    }

    private async Task PutBackAsync(RecordingMove copying, MoveHold why, CancellationToken cancellationToken)
    {
        if (await moves.StepAsync(copying, copying.PutBack(Now()), cancellationToken))
        {
            memory.PutBack(copying.RecordingId, why, clock.GetUtcNow());
            run = run with { PutBack = run.PutBack + 1 };
        }
    }

    private async Task GivenUpAsync(RecordingMove row, string reason, CancellationToken cancellationToken)
    {
        if (!await moves.StepAsync(row, row.GivenUp(reason, Now()), cancellationToken))
        {
            return;
        }

        memory.MovedOn(row.RecordingId);
        run = run with { Failed = run.Failed + 1 };
        logger.LogWarning(
            "Recording {Recording} was not moved from {From} to {To}: {Reason}. It stays where its row says it is.",
            row.RecordingId.Wire,
            row.From.Value,
            row.To.Value,
            reason);
    }

    private async Task OutOfRoomAsync(RecordingMove copying, CancellationToken cancellationToken)
    {
        await GivenUpAsync(copying, MoveProblems.NoRoomLeft, cancellationToken);

        foreach (RecordingMove waiting in (await moves.ListAsync(cancellationToken)).Where(row => BoundForTheSameDisk(row, copying)))
        {
            await GivenUpAsync(waiting, MoveProblems.NoRoomLeft, cancellationToken);
        }
    }

    private async Task BeginNextAsync(MoveSurroundings around, CancellationToken cancellationToken)
    {
        IReadOnlyList<RecordingMove> rows = await moves.ListAsync(cancellationToken);

        if (rows.Any(row => row.Step is RecordingMoveStep.Copying))
        {
            return;
        }

        IEnumerable<RecordingMove> inTurn = rows
            .Where(row => row.Step is RecordingMoveStep.Waiting)
            .OrderBy(memory.WasTurnedAway)
            .ThenBy(memory.LastTurnedAway);

        foreach (RecordingMove waiting in inTurn)
        {
            if (await TookTheTurnAsync(waiting, around, cancellationToken))
            {
                return;
            }
        }
    }

    private async Task<bool> TookTheTurnAsync(RecordingMove waiting, MoveSurroundings around, CancellationToken cancellationToken)
    {
        if (!await MayBeCopiedAsync(waiting, around, cancellationToken)
            || await service.BeginAsync(waiting, cancellationToken) is not { } copying)
        {
            return false;
        }

        int putBackBefore = run.PutBack;
        CopyReading reading = await AskAsync(copying, cancellationToken);

        run = run with { Begun = run.Begun + 1 };
        await UndisturbedAsync(() => ApplyAsync(copying, reading, cancellationToken), copying);

        if (run.PutBack == putBackBefore)
        {
            return true;
        }

        run = run with { PutBackAtOnce = run.PutBackAtOnce + 1 };

        return MoveReadings.AnotherMoveTurnedItAway(reading);
    }

    private async Task<bool> MayBeCopiedAsync(RecordingMove waiting, MoveSurroundings around, CancellationToken cancellationToken)
    {
        RecordingId id = waiting.RecordingId;

        if (memory.WhyItRests(waiting, clock.GetUtcNow(), settings.RestAfterBeingPutBack) is not null
            || around.HoldOn(waiting, sources.Reads.IsBeingRead(id)) is not null)
        {
            return false;
        }

        return !await encodes.AnyUnderWayAsync(id, cancellationToken)
            && await SeesWhereItGoesAsync(waiting, around, cancellationToken);
    }

    private async Task<bool> SeesWhereItGoesAsync(RecordingMove waiting, MoveSurroundings around, CancellationToken cancellationToken)
    {
        rootsInSight ??= await LookForTheRootsAsync(cancellationToken);

        MoveSurroundings looked = around with
        {
            OutOfSight = MoveSurroundings.DisksOf([waiting]).Except(rootsInSight).ToHashSet(),
        };

        if (looked.HoldOn(waiting, isUsed: false) is not { } why)
        {
            return true;
        }

        memory.TurnedAway(waiting, why, clock.GetUtcNow());

        return false;
    }

    private async Task<IReadOnlySet<OutputRoot>> LookForTheRootsAsync(CancellationToken cancellationToken)
    {
        DriverCall<IReadOnlyList<StorageDiskDto>> answer = await driver.GetDisksAsync(cancellationToken);
        IReadOnlyList<StorageDiskDto> found = answer.TryGetValue(out IReadOnlyList<StorageDiskDto>? listed) ? listed : [];

        return inSight.Roots(found, await inSight.FoldersAsync(found, cancellationToken));
    }

    private static bool BoundForTheSameDisk(RecordingMove row, RecordingMove full)
        => row.Step is RecordingMoveStep.Waiting && row.To.Equals(full.To);

    private static RecordingFileName FileOf(RecordingMove row) => new(RecordingMove.FileOf(row.RecordingId));

    private DateTime Now() => clock.GetUtcNow().UtcDateTime;
}
