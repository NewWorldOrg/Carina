using Carina.Domain.Recordings;
using Carina.Domain.Reservations;

namespace Carina.TestSupport;

public sealed class ShelvedRecordings : IRecordingRepository
{
    public List<Recording> Rows { get; } = [];

    public List<(RecordingId Id, OutputRoot Disk)> Saved { get; } = [];

    public Exception? RefusingToSave { get; set; }

    public Task<Recording?> FindAsync(RecordingId id, CancellationToken cancellationToken)
        => Task.FromResult(Rows.FirstOrDefault(row => row.Id.Equals(id)));

    public Task<IReadOnlyList<Recording>> ListInFlightAsync(CancellationToken cancellationToken)
        => Task.FromResult<IReadOnlyList<Recording>>([.. Rows.Where(row => row.IsInFlight)]);

    public Task<IReadOnlyList<Recording>> ListForReservationAsync(
        ReservationId reservationId,
        CancellationToken cancellationToken)
        => Task.FromResult<IReadOnlyList<Recording>>([.. Rows.Where(row => reservationId.Equals(row.ReservationId))]);

    public Task AddAsync(Recording recording, CancellationToken cancellationToken)
    {
        Rows.Add(recording);

        return Task.CompletedTask;
    }

    public Task SaveAsync(Recording recording, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(recording);

        if (RefusingToSave is { } refusal)
        {
            return Task.FromException(refusal);
        }

        Saved.Add((recording.Id, recording.OutputRoot));

        return Task.CompletedTask;
    }
}
