using Carina.Domain.Recordings;

namespace Carina.Domain.Logs;

public interface ILogRecordingReader
{
    Task<LogRecordingTimes?> FindAsync(RecordingId recording, CancellationToken cancellationToken);

    Task<IReadOnlyList<string>> NamesBetweenAsync(DateTime? from, DateTime? to, CancellationToken cancellationToken);
}
