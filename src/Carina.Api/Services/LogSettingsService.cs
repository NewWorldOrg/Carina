using Carina.Api.Common;
using Carina.Domain.Logs;

namespace Carina.Api.Services;

public sealed record LogSettingsRead(int? RetentionDays);

public sealed class LogSettingsService(
    ILogSettingsRepository settings,
    LogRetentionDomainService retention,
    ILogger<LogSettingsService> logger)
{
    private static readonly string BadRetention
        = $"Log lines are kept for {string.Join(", ", LogSettings.RetentionDaysOffered)} days, or without an end.";

    public async Task<ServiceResult<LogSettingsRead>> ReadAsync(CancellationToken cancellationToken)
        => ServiceResult<LogSettingsRead>.Success(
            new LogSettingsRead(LogSettings.RetentionDaysOver(await settings.ReadAsync(cancellationToken))));

    public async Task<ServiceResult<LogSettingsRead>> ChangeRetentionAsync(int? retentionDays, CancellationToken cancellationToken)
    {
        LogRetentionChange change = await retention.ChangeAsync(retentionDays, cancellationToken);

        if (change.Settings is not { } changed)
        {
            return ServiceResult<LogSettingsRead>.Failure(BadRetention);
        }

        Say(changed.RetentionDays, change.Forgotten);

        return ServiceResult<LogSettingsRead>.Success(new LogSettingsRead(changed.RetentionDays));
    }

    private void Say(int? days, int forgotten)
    {
        if (days is null)
        {
            logger.LogInformation("Log lines are kept without an end from now on.");

            return;
        }

        logger.LogInformation(
            "Log lines are kept for {Days} day(s) from now on; {Forgotten} older line(s) were forgotten.",
            days,
            forgotten);
    }
}
