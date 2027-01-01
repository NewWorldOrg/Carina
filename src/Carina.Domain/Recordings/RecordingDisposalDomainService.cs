using Carina.Domain.Base;
using Carina.Domain.Encodings;

namespace Carina.Domain.Recordings;

public sealed class RecordingDisposalDomainService(
    IRecordingDirectory recordings,
    IRecordingEncodes encodes,
    IRecordingMoveRepository moves,
    IRecordingDisposals disposals,
    IRecordingFileWeigher files,
    IAtomicWrite writes,
    TimeProvider clock)
{
    public async Task<RecordingDisposal> WeighAsync(RecordingId id, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(id);

        RecordingDisposal weighed = await WeighInOneWriteAsync(id, cancellationToken);

        return weighed.Refusal is RecordingDisposalRefusal.StillBeingWritten
            && await WaitsForItsDiskToBeConcludedAsync(id, cancellationToken)
            ? RecordingDisposal.Refused(RecordingDisposalRefusal.DiskOutOfReach)
            : weighed;
    }

    public async Task<bool> RowMayGoAsync(RecordingId id, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(id);

        return !await encodes.AnyUnderWayAsync(id, cancellationToken);
    }

    public async Task<RecordingDiscard> DiscardAsync(RecordingDisposal weighed, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(weighed);

        if (weighed.Recording is not { } erased)
        {
            throw new InvalidOperationException("Only a recording that was weighed and not refused has its row taken away.");
        }

        return await writes.AllOrNothingAsync(
            async writing =>
            {
                await moves.TakeTurnAsync(writing);

                return await moves.FindAsync(erased.Id, writing) is { IsUnderWay: true }
                    ? RecordingDiscard.BeingMoved
                    : await recordings.DiscardAsync(erased.Id, erased.OutputRoot, writing);
            },
            cancellationToken);
    }

    private async Task<RecordingDisposal> WeighInOneWriteAsync(RecordingId id, CancellationToken cancellationToken)
    {
        RecordingDisposal? weighed = null;

        try
        {
            return await writes.AllOrNothingAsync(
                async writing =>
                {
                    await moves.TakeTurnAsync(writing);

                    return weighed = await WeighInTurnAsync(id, writing);
                },
                cancellationToken);
        }
        catch
        {
            weighed?.Dispose();

            throw;
        }
    }

    private async Task<bool> WaitsForItsDiskToBeConcludedAsync(RecordingId id, CancellationToken cancellationToken)
    {
        if (await recordings.FindAsync(id, cancellationToken) is not { IsInFlight: true } recording
            || recording.MayStillBeWritten(clock.GetUtcNow().UtcDateTime))
        {
            return false;
        }

        return (await files.WeighAsync(recording.OutputRoot, recording.FileName, cancellationToken)).IsUnanswered;
    }

    private async Task<RecordingDisposal> WeighInTurnAsync(RecordingId id, CancellationToken writing)
    {
        if (await recordings.FindAsync(id, writing) is not { } recording)
        {
            return RecordingDisposal.Refused(RecordingDisposalRefusal.NoSuchRecording);
        }

        if (recording.IsInFlight)
        {
            return RecordingDisposal.Refused(RecordingDisposalRefusal.StillBeingWritten);
        }

        if (await encodes.AnyUnderWayAsync(id, writing))
        {
            return RecordingDisposal.Refused(RecordingDisposalRefusal.BeingEncoded);
        }

        if (await moves.FindAsync(id, writing) is { Step: RecordingMoveStep.Copying or RecordingMoveStep.Switched })
        {
            return RecordingDisposal.Refused(RecordingDisposalRefusal.BeingMoved);
        }

        await moves.WithdrawAsync(id, writing);

        bool noFileIsExpected = await NoFileIsExpectedOnTheDiskOfAsync(recording, writing);

        return disposals.Begin(id) is { } held
            ? RecordingDisposal.Of(recording, noFileIsExpected, held)
            : RecordingDisposal.Refused(RecordingDisposalRefusal.AlreadyBeingThrownAway);
    }

    private async Task<bool> NoFileIsExpectedOnTheDiskOfAsync(Recording recording, CancellationToken writing)
    {
        bool mayHaveLeftOne = RecordingFaults.MayHaveLeftAFile(
            recording.FileSizeObserved,
            recording.WrittenDurationMs,
            recording.CcTotalPackets,
            recording.OutcomeDetail);

        if (mayHaveLeftOne)
        {
            return false;
        }

        IReadOnlyList<MoveCandidate> onItsDisk = await moves.OnDiskAsync(recording.OutputRoot, writing);

        if (onItsDisk.Any(held => held.InFlight || held.MayHaveLeftAFile))
        {
            return false;
        }

        IReadOnlyList<RecordingMove> asked = await moves.ListAsync(writing);

        return !asked.Any(move => move.Step is RecordingMoveStep.Switched && move.From.Equals(recording.OutputRoot));
    }
}
