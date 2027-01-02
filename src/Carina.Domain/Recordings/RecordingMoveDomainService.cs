using Carina.Domain.Base;

namespace Carina.Domain.Recordings;

public sealed class RecordingMoveDomainService(
    IRecordingMoveRepository moves,
    IRecordingRepository recordings,
    IRecordingDisposals disposals,
    IAtomicWrite writes,
    TimeProvider timeProvider)
{
    public const string TargetLost = "targetNotInPlace";

    public const string NotWhereTheMoveLeftIt = "recordingNotOnEitherDisk";

    public async Task<MovePlan?> PlanAsync(MoveWish wish, IReadOnlyList<MoveTarget> targets, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(wish);
        ArgumentNullException.ThrowIfNull(targets);

        if (await AskedAsync(wish, cancellationToken) is not { } asked)
        {
            return null;
        }

        IReadOnlyList<RecordingMove> rows = await moves.ListAsync(cancellationToken);
        IReadOnlyList<MoveCandidate> weighedSince = await WeighedSinceAsync(rows, cancellationToken);

        return new MovePlan(
            asked.Count,
            [.. targets.Where(target => !target.Disk.Equals(wish.From)).Select(target => Line(target, asked, rows, weighedSince))]);
    }

    public async Task<MoveAsked> AskAsync(
        MoveWish wish,
        OutputRoot to,
        IReadOnlyList<MoveTarget> targets,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(wish);
        ArgumentNullException.ThrowIfNull(to);
        ArgumentNullException.ThrowIfNull(targets);

        if (targets.FirstOrDefault(candidate => candidate.Disk.Equals(to)) is not { } target || to.Equals(wish.From))
        {
            return MoveAsked.Refused(MoveRefusal.CannotBeUsed, to);
        }

        return await writes.AllOrNothingAsync(
            async writing =>
            {
                await moves.TakeTurnAsync(writing);

                return await AskInTurnAsync(wish, target, writing);
            },
            cancellationToken);
    }

    public async Task<int> StopAsync(MoveWish wish, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(wish);

        return await writes.AllOrNothingAsync(
            async writing =>
            {
                await moves.TakeTurnAsync(writing);

                int stopped = 0;

                foreach (RecordingMove row in wish.Among(await moves.ListAsync(writing)).Where(row => row.IsUnderWay))
                {
                    stopped += await StoppedAsync(row, writing) ? 1 : 0;
                }

                return stopped;
            },
            cancellationToken);
    }

    public async Task<int> ForgetAsync(MoveWish wish, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(wish);

        return await writes.AllOrNothingAsync(
            async writing =>
            {
                await moves.TakeTurnAsync(writing);

                return await ForgetFailuresAsync(wish, writing);
            },
            cancellationToken);
    }

    public async Task<RecordingMove?> BeginAsync(RecordingMove waiting, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(waiting);

        RecordingMove copying = waiting.Begun(Now());

        return await writes.AllOrNothingAsync(
            async writing =>
            {
                await moves.TakeTurnAsync(writing);

                return await IsFreeToLeaveAsync(waiting, writing) && await moves.StepAsync(waiting, copying, writing)
                    ? copying
                    : null;
            },
            cancellationToken);
    }

    public async Task<bool> SwitchAsync(RecordingMove copied, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(copied);

        return await writes.AllOrNothingAsync(
            async writing =>
            {
                await moves.TakeTurnAsync(writing);

                if (disposals.IsUnderWay(copied.RecordingId)
                    || await recordings.FindAsync(copied.RecordingId, writing) is not { } recording)
                {
                    return false;
                }

                if (!recording.OutputRoot.Equals(copied.From) || recording.IsInFlight)
                {
                    await moves.StepAsync(copied, copied.GivenUp(NotWhereTheMoveLeftIt, Now()), writing);

                    return false;
                }

                if (!await moves.StepAsync(copied, copied.InPlace(Now()), writing))
                {
                    return false;
                }

                recording.MovedTo(copied.To);
                await recordings.SaveAsync(recording, writing);

                return true;
            },
            cancellationToken);
    }

    public async Task<bool> SwitchBackAsync(RecordingMove switched, bool keepWhy, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(switched);

        if (switched.Step is not RecordingMoveStep.Switched)
        {
            throw new InvalidOperationException("Only a recording whose row was switched to the other disk is switched back.");
        }

        return await writes.AllOrNothingAsync(
            async writing =>
            {
                await moves.TakeTurnAsync(writing);

                if (disposals.IsUnderWay(switched.RecordingId))
                {
                    return false;
                }

                bool rowWritten = keepWhy
                    ? await moves.StepAsync(switched, switched.GivenUp(TargetLost, Now()), writing)
                    : await moves.RemoveAsync(switched, writing);

                if (!rowWritten || await recordings.FindAsync(switched.RecordingId, writing) is not { } recording)
                {
                    return false;
                }

                if (recording.OutputRoot.Equals(switched.To))
                {
                    recording.MovedTo(switched.From);
                    await recordings.SaveAsync(recording, writing);
                }

                return true;
            },
            cancellationToken);
    }

    private async Task<MoveAsked> AskInTurnAsync(MoveWish wish, MoveTarget target, CancellationToken writing)
    {
        if (await AskedAsync(wish, writing) is not { } asked)
        {
            return MoveAsked.Refused(MoveRefusal.NoSuchRecording, target.Disk);
        }

        IReadOnlyList<RecordingMove> rows = await moves.ListAsync(writing);
        IReadOnlyList<MoveCandidate> leaving = MoveWeighing.LeavingFor(asked, target.Disk);

        if (MoveWeighing.LeavesADiskBoundElsewhere(leaving, rows, target.Disk))
        {
            return MoveAsked.Refused(MoveRefusal.AnotherTarget, target.Disk);
        }

        DateTime now = Now();
        IReadOnlyList<MoveCandidate> fresh = MoveWeighing.NotYetAsked(leaving, rows);

        if (fresh.Any(candidate => disposals.IsUnderWay(candidate.Id)))
        {
            return MoveAsked.Refused(MoveRefusal.BeingThrownAway, target.Disk);
        }

        if (MoveWeighing.Short(target, fresh, rows, await WeighedSinceAsync(rows, writing)) > 0)
        {
            return MoveAsked.Refused(MoveRefusal.NoRoom, target.Disk);
        }

        await ForgetFailuresAsync(wish, writing);

        int written = await moves.AskAsync(
            [.. fresh.Select(candidate => RecordingMove.Asked(
                candidate.Id,
                candidate.Disk,
                target.Disk,
                candidate.InFlight ? null : candidate.Bytes,
                now))],
            writing);

        return new MoveAsked(null, target.Disk, written, asked.Count - leaving.Count);
    }

    private Task<int> ForgetFailuresAsync(MoveWish wish, CancellationToken writing)
        => wish.From is { } from
            ? moves.ForgetAsync(from, RecordingMoveStep.Failed, writing)
            : moves.ForgetAsync(wish.Recordings, RecordingMoveStep.Failed, writing);

    private async Task<IReadOnlyList<MoveCandidate>?> AskedAsync(MoveWish wish, CancellationToken cancellationToken)
    {
        if (wish.From is { } from)
        {
            return await moves.OnDiskAsync(from, cancellationToken);
        }

        IReadOnlyList<MoveCandidate> named = await moves.CandidatesAsync(wish.Recordings, cancellationToken);

        return named.Count == wish.Recordings.Count ? named : null;
    }

    private async Task<bool> IsFreeToLeaveAsync(RecordingMove waiting, CancellationToken writing)
        => !disposals.IsUnderWay(waiting.RecordingId)
           && await recordings.FindAsync(waiting.RecordingId, writing) is { IsInFlight: false } recording
           && recording.OutputRoot.Equals(waiting.From);

    private async Task<bool> StoppedAsync(RecordingMove row, CancellationToken writing)
    {
        if (row.StopAsked)
        {
            return false;
        }

        return row.Step is RecordingMoveStep.Waiting
            ? await moves.RemoveAsync(row, writing)
            : await moves.StepAsync(row, row.ToBeStopped(Now()), writing);
    }

    private async Task<IReadOnlyList<MoveCandidate>> WeighedSinceAsync(IReadOnlyList<RecordingMove> rows, CancellationToken cancellationToken)
        => MoveWeighing.Unweighed(rows) is { Count: > 0 } unweighed
            ? await moves.CandidatesAsync(unweighed, cancellationToken)
            : [];

    private static MovePlanLine Line(
        MoveTarget target,
        IReadOnlyList<MoveCandidate> asked,
        IReadOnlyList<RecordingMove> rows,
        IReadOnlyList<MoveCandidate> weighedSince)
    {
        IReadOnlyList<MoveCandidate> fresh = MoveWeighing.NotYetAsked(MoveWeighing.LeavingFor(asked, target.Disk), rows);

        return new MovePlanLine(
            target.Disk,
            target.FreeBytes,
            fresh.Count,
            MoveWeighing.Bytes(fresh),
            MoveWeighing.Short(target, fresh, rows, weighedSince));
    }

    private DateTime Now() => timeProvider.GetUtcNow().UtcDateTime;
}
