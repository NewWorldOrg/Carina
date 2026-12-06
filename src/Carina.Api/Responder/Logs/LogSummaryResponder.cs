using Carina.Api.Services;

namespace Carina.Api.Responder.Logs;

public sealed record LogSummaryResponder(long Errors24h, long Warnings24h, bool DriverReadable)
{
    public static LogSummaryResponder Of(LogSummaryRead read)
    {
        ArgumentNullException.ThrowIfNull(read);

        return new LogSummaryResponder(read.Errors, read.Warnings, read.DriverReadable);
    }
}
