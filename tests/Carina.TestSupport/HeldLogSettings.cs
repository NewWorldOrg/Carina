using Carina.Domain.Logs;

namespace Carina.TestSupport;

public sealed class HeldLogSettings : ILogSettingsRepository
{
    private LogSettings? held;

    public int Saves { get; private set; }

    public int PositionSaves { get; private set; }

    public void Hold(int? retentionDays) => held = LogSettings.Set(retentionDays);

    public void HoldDriverPosition(string? bootId, long seq)
        => held = LogSettings.Rehydrate(LogSettings.TheOnlyRow, held?.RetentionDays, bootId, seq);

    public Task<LogSettings?> ReadAsync(CancellationToken cancellationToken) => Task.FromResult(held);

    public Task SaveAsync(LogSettings settings, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(settings);

        DriverLogPosition kept = LogSettings.DriverPositionOver(held);
        held = LogSettings.Rehydrate(settings.Id, settings.RetentionDays, kept.BootId, kept.Seq);
        Saves++;

        return Task.CompletedTask;
    }

    public Task SaveDriverPositionAsync(DriverLogPosition position, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(position);

        HoldDriverPosition(position.BootId, position.Seq);
        PositionSaves++;

        return Task.CompletedTask;
    }
}
