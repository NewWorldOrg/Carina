using Carina.Domain.Logs;

namespace Carina.TestSupport;

public sealed class HeldLogSettings : ILogSettingsRepository
{
    private LogSettings? held;

    public int Saves { get; private set; }

    public int PositionSaves { get; private set; }

    public void Hold(int? retentionDays) => held = LogSettings.Set(retentionDays);

    public void HoldDriverPosition(string? bootId, long seq)
    {
        DriverLogPosition earlier = LogSettings.DriverEarlierPositionOver(held);
        held = LogSettings.Rehydrate(LogSettings.TheOnlyRow, held?.RetentionDays, bootId, seq, earlier.BootId, earlier.Seq);
    }

    public void HoldDriverEarlierPosition(string? bootId, long seq)
    {
        DriverLogPosition current = LogSettings.DriverPositionOver(held);
        held = LogSettings.Rehydrate(LogSettings.TheOnlyRow, held?.RetentionDays, current.BootId, current.Seq, bootId, seq);
    }

    public Task<LogSettings?> ReadAsync(CancellationToken cancellationToken) => Task.FromResult(held);

    public Task SaveAsync(LogSettings settings, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(settings);

        DriverLogPosition kept = LogSettings.DriverPositionOver(held);
        DriverLogPosition earlier = LogSettings.DriverEarlierPositionOver(held);
        held = LogSettings.Rehydrate(settings.Id, settings.RetentionDays, kept.BootId, kept.Seq, earlier.BootId, earlier.Seq);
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

    public Task SaveDriverEarlierPositionAsync(DriverLogPosition position, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(position);

        HoldDriverEarlierPosition(position.BootId, position.Seq);
        PositionSaves++;

        return Task.CompletedTask;
    }
}
