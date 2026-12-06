using Carina.Api.Common;
using Carina.Domain.Logs;

namespace Carina.Api.Services;

public sealed record LogSettingsRead(int? RetentionDays);

public sealed class LogSettingsService(ILogSettingsRepository settings, LogRetentionDomainService retention)
{
    private static readonly string BadRetention
        = $"Log lines are kept for {string.Join(", ", LogSettings.RetentionDaysOffered)} days, or without an end.";

    public async Task<ServiceResult<LogSettingsRead>> ReadAsync(CancellationToken cancellationToken)
        => ServiceResult<LogSettingsRead>.Success(
            new LogSettingsRead(LogSettings.RetentionDaysOver(await settings.ReadAsync(cancellationToken))));

    public async Task<ServiceResult<LogSettingsRead>> ChangeRetentionAsync(int? retentionDays, CancellationToken cancellationToken)
    {
        LogRetentionChange change = await retention.ChangeAsync(retentionDays, cancellationToken);

        return change.Settings is { } changed
            ? ServiceResult<LogSettingsRead>.Success(new LogSettingsRead(changed.RetentionDays))
            : ServiceResult<LogSettingsRead>.Failure(BadRetention);
    }
}
