using Carina.Domain.Logs;

namespace Carina.Api.Common;

public static class LogLineFilters
{
    public const string Refusal =
        "The service is api or driver, each level is information, warning or error, and a recording is named by "
        + "the thirty-two hexadecimal digits the ledger holds, without separators.";

    public static LogLineFilter? Read(LogSource? source, LogLevelChoice[]? level, string? q, string? recording)
    {
        if (recording is not null && RecordingIdText.Read(recording) is null)
        {
            return null;
        }

        return LogLineFilter.For(source, level, q, RecordingIdText.Read(recording));
    }
}
