using Carina.Domain.Logs;

namespace Carina.TestSupport;

public sealed class HeldLogSettings : ILogSettingsRepository
{
    private LogSettings? held;

    public int Saves { get; private set; }

    public void Hold(int? retentionDays) => held = LogSettings.Set(retentionDays);

    public Task<LogSettings?> ReadAsync(CancellationToken cancellationToken) => Task.FromResult(held);

    public Task SaveAsync(LogSettings settings, CancellationToken cancellationToken)
    {
        held = settings;
        Saves++;

        return Task.CompletedTask;
    }
}
