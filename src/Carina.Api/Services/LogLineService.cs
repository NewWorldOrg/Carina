using System.Globalization;

using Carina.Api.Common;
using Carina.Api.Responder.Logs;
using Carina.Domain.DriverStatus;
using Carina.Domain.Logs;
using Carina.Infrastructure.Logs;

namespace Carina.Api.Services;

public sealed record LogSummaryRead(long Errors, long Warnings, bool DriverReadable);

public sealed record LogExportStart(string FileName, string MediaType, Func<Stream, CancellationToken, Task> WriteAsync);

public sealed record LogExportHosts(IReadOnlyList<string> Names);

public sealed class LogLineService(
    LogLineDomainService lines,
    ILogLineRepository repository,
    DriverLogReadability readability,
    IDriverStatusReader driver,
    LogExportLimits limits,
    LogExportHosts hosts,
    TimeProvider clock)
{
    public static readonly TimeSpan Summarised = TimeSpan.FromHours(24);

    public string TooLarge
        => $"The lines chosen come to more than {limits.RefusedAbove.ToString(CultureInfo.InvariantCulture)} bytes before "
            + "compression; narrow the period.";

    public async Task<ServiceResult<LogLinePage>> ListAsync(LogLineAsk ask, CancellationToken cancellationToken)
        => ServiceResult<LogLinePage>.Success(await lines.ListAsync(ask, cancellationToken));

    public async Task<ServiceResult<LogExportSize>> SizeAsync(LogLineFilter filter, CancellationToken cancellationToken)
        => ServiceResult<LogExportSize>.Success(await lines.SizeAsync(filter, limits, cancellationToken));

    public async Task<ServiceResult<LogExportStart>> ExportAsync(
        LogLineFilter filter,
        bool redact,
        CancellationToken cancellationToken)
    {
        DateTimeOffset at = clock.GetUtcNow();
        LogLineExport export = await lines.ExportAsync(filter, limits, redact ? hosts.Names : null, cancellationToken);

        if (export.Size.TooLarge)
        {
            return ServiceResult<LogExportStart>.Failure(TooLarge);
        }

        LogExportHeading heading = new(at, export, ProcessRecord.Version, await DriverVersionAsync(cancellationToken));

        return ServiceResult<LogExportStart>.Success(new LogExportStart(
            LogExportText.FileName(at, export.Size.Compressed),
            LogExportText.MediaTypeOf(export.Size.Compressed),
            (body, token) => LogExportText.WriteAsync(body, heading, token)));
    }

    public async Task<ServiceResult<LogSummaryRead>> SummaryAsync(CancellationToken cancellationToken)
    {
        LogLineTally tally = await repository.TallySinceAsync((clock.GetUtcNow() - Summarised).UtcDateTime, cancellationToken);

        return ServiceResult<LogSummaryRead>.Success(new LogSummaryRead(tally.Errors, tally.Warnings, readability.Readable));
    }

    private async Task<string?> DriverVersionAsync(CancellationToken cancellationToken)
        => (await driver.ReadAsync(cancellationToken)).Hello?.Version is { Length: > 0 } version ? version : null;
}
