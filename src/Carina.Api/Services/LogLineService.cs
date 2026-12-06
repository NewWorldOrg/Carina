using Carina.Api.Common;
using Carina.Api.Responder.Logs;
using Carina.Domain.Logs;
using Carina.Infrastructure.Logs;

namespace Carina.Api.Services;

public sealed record LogSummaryRead(long Errors, long Warnings, bool DriverReadable);

public sealed record LogExportFile(string FileName, byte[] Content);

public sealed class LogLineService(
    LogLineDomainService lines,
    ILogLineRepository repository,
    DriverLogReadability readability,
    TimeProvider clock)
{
    public static readonly TimeSpan Summarised = TimeSpan.FromHours(24);

    public async Task<ServiceResult<LogLinePage>> ListAsync(LogLineAsk ask, CancellationToken cancellationToken)
        => ServiceResult<LogLinePage>.Success(await lines.ListAsync(ask, cancellationToken));

    public async Task<ServiceResult<LogExportFile>> ExportAsync(LogLineFilter filter, CancellationToken cancellationToken)
    {
        DateTimeOffset at = clock.GetUtcNow();
        LogLineExport export = await lines.ExportAsync(filter, cancellationToken);

        return ServiceResult<LogExportFile>.Success(new LogExportFile(LogExportText.FileName(at), LogExportText.Bytes(export)));
    }

    public async Task<ServiceResult<LogSummaryRead>> SummaryAsync(CancellationToken cancellationToken)
    {
        LogLineTally tally = await repository.TallySinceAsync((clock.GetUtcNow() - Summarised).UtcDateTime, cancellationToken);

        return ServiceResult<LogSummaryRead>.Success(new LogSummaryRead(tally.Errors, tally.Warnings, readability.Readable));
    }
}
