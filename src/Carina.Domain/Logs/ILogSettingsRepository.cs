namespace Carina.Domain.Logs;

public interface ILogSettingsRepository
{
    Task<LogSettings?> ReadAsync(CancellationToken cancellationToken);

    Task SaveAsync(LogSettings settings, CancellationToken cancellationToken);

    Task SaveDriverPositionAsync(DriverLogPosition position, CancellationToken cancellationToken);

    Task SaveDriverEarlierPositionAsync(DriverLogPosition position, CancellationToken cancellationToken);
}
