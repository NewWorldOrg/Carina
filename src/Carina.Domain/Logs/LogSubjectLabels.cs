using Carina.Domain.Encodings;
using Carina.Domain.Recordings;
using Carina.Domain.Reservations;

namespace Carina.Domain.Logs;

public sealed record LogJobRecording(RecordingId Recording, string? Name);

public sealed record LogSubjectLabels(
    IReadOnlyDictionary<RecordingId, string> Recordings,
    IReadOnlyDictionary<EncodeJobId, LogJobRecording> EncodeJobs,
    IReadOnlyDictionary<ReservationId, string> Reservations)
{
    public static LogSubjectLabels None { get; } = new(
        new Dictionary<RecordingId, string>(),
        new Dictionary<EncodeJobId, LogJobRecording>(),
        new Dictionary<ReservationId, string>());
}
