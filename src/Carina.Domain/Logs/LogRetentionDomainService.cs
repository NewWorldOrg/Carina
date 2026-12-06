namespace Carina.Domain.Logs;

public sealed class LogRetentionDomainService(
    ILogSettingsRepository settings,
    ILogLineRepository lines,
    TimeProvider clock)
{
    public async Task<int> ForgetExpiredAsync(CancellationToken cancellationToken)
        => await ForgetPastAsync(await settings.ReadAsync(cancellationToken), cancellationToken);

    public async Task<LogRetentionChange> ChangeAsync(int? retentionDays, CancellationToken cancellationToken)
    {
        if (!LogSettings.Offers(retentionDays))
        {
            return LogRetentionChange.Refused;
        }

        LogSettings? held = await settings.ReadAsync(cancellationToken);
        LogSettings changed = LogSettings.Set(retentionDays);

        await settings.SaveAsync(changed, cancellationToken);

        int forgotten = changed.KeepsLessThan(held) ? await ForgetPastAsync(changed, cancellationToken) : 0;

        return new LogRetentionChange(changed, forgotten);
    }

    private async Task<int> ForgetPastAsync(LogSettings? held, CancellationToken cancellationToken)
        => held?.ForgetsBefore(clock.GetUtcNow().UtcDateTime) is { } before
            ? await lines.ForgetWrittenBeforeAsync(before, cancellationToken)
            : 0;
}
