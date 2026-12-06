using Carina.Domain.Encodings;
using Carina.Domain.Recordings;
using Carina.Domain.Reservations;

namespace Carina.Domain.Logs;

public interface ILogSubjectLabelReader
{
    Task<LogSubjectLabels> ReadAsync(
        IReadOnlyCollection<RecordingId> recordings,
        IReadOnlyCollection<EncodeJobId> encodeJobs,
        IReadOnlyCollection<ReservationId> reservations,
        CancellationToken cancellationToken);
}
