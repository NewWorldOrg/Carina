using Carina.Domain.Logs;

namespace Carina.Api.Common;

public static class LogLineFilters
{
    public const string Refusal =
        "The service is api or driver, each level is information, warning or error, a recording is named by "
        + "the thirty-two hexadecimal digits the ledger holds, without separators, and a period is from and to as "
        + "ISO 8601 moments, to not before from.";

    public static LogLineFilter? Read(
        LogSource? source,
        LogLevelChoice[]? level,
        string? q,
        string? recording,
        DateTimeOffset? from,
        DateTimeOffset? to)
    {
        if (recording is not null && RecordingIdText.Read(recording) is null)
        {
            return null;
        }

        return LogLineFilter.For(source, level, q, RecordingIdText.Read(recording), from?.UtcDateTime, to?.UtcDateTime);
    }
}
