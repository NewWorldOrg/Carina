using Carina.Domain.Logs;
using Carina.Domain.Recordings;

namespace Carina.TestSupport;

public sealed class HeldLogRecordings : ILogRecordingReader
{
    public Dictionary<RecordingId, LogRecordingTimes> Recordings { get; } = [];

    public Task<LogRecordingTimes?> FindAsync(RecordingId recording, CancellationToken cancellationToken)
        => Task.FromResult(Recordings.GetValueOrDefault(recording));

    public Task<IReadOnlyList<string>> NamesBetweenAsync(DateTime? from, DateTime? to, CancellationToken cancellationToken)
    {
        IReadOnlyList<string> names =
        [
            .. Recordings.Values
                .Where(recording => to is not { } last || recording.StartedAt <= last)
                .Where(recording => from is not { } first || recording.StoppedAt is not { } stopped || stopped >= first)
                .Select(recording => recording.Name)
                .Distinct(StringComparer.Ordinal),
        ];

        return Task.FromResult(names);
    }
}
