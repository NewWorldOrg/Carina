using Carina.Domain.Encodings;
using Carina.Domain.Logs;
using Carina.Domain.Recordings;
using Carina.Domain.Reservations;

namespace Carina.TestSupport;

public sealed class HeldLogSubjectLabels : ILogSubjectLabelReader
{
    public Dictionary<RecordingId, string> Recordings { get; } = [];

    public Dictionary<EncodeJobId, LogJobRecording> EncodeJobs { get; } = [];

    public Dictionary<ReservationId, string> Reservations { get; } = [];

    public int Reads { get; private set; }

    public Task<LogSubjectLabels> ReadAsync(
        IReadOnlyCollection<RecordingId> recordings,
        IReadOnlyCollection<EncodeJobId> encodeJobs,
        IReadOnlyCollection<ReservationId> reservations,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(recordings);
        ArgumentNullException.ThrowIfNull(encodeJobs);
        ArgumentNullException.ThrowIfNull(reservations);

        Reads++;

        return Task.FromResult(new LogSubjectLabels(
            Recordings.Where(held => recordings.Contains(held.Key)).ToDictionary(),
            EncodeJobs.Where(held => encodeJobs.Contains(held.Key)).ToDictionary(),
            Reservations.Where(held => reservations.Contains(held.Key)).ToDictionary()));
    }
}
