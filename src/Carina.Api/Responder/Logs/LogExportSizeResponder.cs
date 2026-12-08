using Carina.Domain.Logs;

namespace Carina.Api.Responder.Logs;

public sealed record LogExportSizeResponder(long Lines, long Bytes, bool Compressed, bool TooLarge)
{
    public static LogExportSizeResponder Of(LogExportSize size)
    {
        ArgumentNullException.ThrowIfNull(size);

        return new LogExportSizeResponder(size.Lines, size.Bytes, size.Compressed, size.TooLarge);
    }
}
