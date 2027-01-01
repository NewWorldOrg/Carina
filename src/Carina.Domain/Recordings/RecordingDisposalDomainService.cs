using Carina.Domain.Encodings;

namespace Carina.Domain.Recordings;

public sealed class RecordingDisposalDomainService(
    IRecordingDirectory recordings,
    IRecordingEncodes encodes,
    IRecordingMoveRepository moves)
{
    public async Task<RecordingDisposal> WeighAsync(RecordingId id, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(id);

        if (await recordings.FindAsync(id, cancellationToken) is not { } recording)
        {
            return RecordingDisposal.Refused(RecordingDisposalRefusal.NoSuchRecording);
        }

        if (recording.IsInFlight)
        {
            return RecordingDisposal.Refused(RecordingDisposalRefusal.StillBeingWritten);
        }

        if (await encodes.AnyUnderWayAsync(id, cancellationToken))
        {
            return RecordingDisposal.Refused(RecordingDisposalRefusal.BeingEncoded);
        }

        await moves.WithdrawAsync(id, cancellationToken);

        return await moves.FindAsync(id, cancellationToken) is { IsUnderWay: true }
            ? RecordingDisposal.Refused(RecordingDisposalRefusal.BeingMoved)
            : RecordingDisposal.Of(recording);
    }

    public async Task<bool> RowMayGoAsync(RecordingId id, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(id);

        return !await encodes.AnyUnderWayAsync(id, cancellationToken);
    }
}
