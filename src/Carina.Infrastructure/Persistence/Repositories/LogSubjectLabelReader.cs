using Carina.Domain.Encodings;
using Carina.Domain.Logs;
using Carina.Domain.Recordings;
using Carina.Domain.Reservations;

using Microsoft.EntityFrameworkCore;

namespace Carina.Infrastructure.Persistence.Repositories;

public sealed class LogSubjectLabelReader(CarinaDbContext context) : ILogSubjectLabelReader
{
    public async Task<LogSubjectLabels> ReadAsync(
        IReadOnlyCollection<RecordingId> recordings,
        IReadOnlyCollection<EncodeJobId> encodeJobs,
        IReadOnlyCollection<ReservationId> reservations,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(recordings);
        ArgumentNullException.ThrowIfNull(encodeJobs);
        ArgumentNullException.ThrowIfNull(reservations);

        Dictionary<EncodeJobId, RecordingId> owners = await OwnersAsync(encodeJobs, cancellationToken);
        Dictionary<RecordingId, string> names = await RecordingNamesAsync(
            [.. recordings.Concat(owners.Values).Distinct()],
            cancellationToken);

        return new LogSubjectLabels(
            recordings.Where(names.ContainsKey).Distinct().ToDictionary(id => id, id => names[id]),
            owners.ToDictionary(
                owner => owner.Key,
                owner => new LogJobRecording(owner.Value, names.GetValueOrDefault(owner.Value))),
            await ReservationNamesAsync(reservations, cancellationToken));
    }

    private async Task<Dictionary<EncodeJobId, RecordingId>> OwnersAsync(
        IReadOnlyCollection<EncodeJobId> asked,
        CancellationToken cancellationToken)
    {
        if (asked.Count is 0)
        {
            return [];
        }

        EncodeJobId[] named = [.. asked.Distinct()];
        List<HeldOwner> held = await context.Set<EncodeJob>()
            .AsNoTracking()
            .Where(job => named.Contains(job.Id))
            .Select(job => new HeldOwner(job.Id, job.RecordingId))
            .ToListAsync(cancellationToken);

        return held.ToDictionary(owner => owner.Job, owner => owner.Recording);
    }

    private async Task<Dictionary<RecordingId, string>> RecordingNamesAsync(
        RecordingId[] asked,
        CancellationToken cancellationToken)
    {
        if (asked.Length is 0)
        {
            return [];
        }

        List<HeldRecordingName> held = await context.Set<Recording>()
            .AsNoTracking()
            .Where(recording => asked.Contains(recording.Id))
            .Select(recording => new HeldRecordingName(recording.Id, recording.SnapshotName))
            .ToListAsync(cancellationToken);

        return held.ToDictionary(recording => recording.Id, recording => recording.Name);
    }

    private async Task<Dictionary<ReservationId, string>> ReservationNamesAsync(
        IReadOnlyCollection<ReservationId> asked,
        CancellationToken cancellationToken)
    {
        if (asked.Count is 0)
        {
            return [];
        }

        ReservationId[] named = [.. asked.Distinct()];
        List<HeldReservationName> held = await context.Set<Reservation>()
            .AsNoTracking()
            .Where(reservation => named.Contains(reservation.Id))
            .Select(reservation => new HeldReservationName(reservation.Id, reservation.SnapshotName))
            .ToListAsync(cancellationToken);

        return held.ToDictionary(reservation => reservation.Id, reservation => reservation.Name);
    }

    private sealed record HeldOwner(EncodeJobId Job, RecordingId Recording);

    private sealed record HeldRecordingName(RecordingId Id, string Name);

    private sealed record HeldReservationName(ReservationId Id, string Name);
}
