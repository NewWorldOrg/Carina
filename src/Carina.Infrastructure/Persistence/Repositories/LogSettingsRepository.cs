using Carina.Domain.Logs;

using Microsoft.EntityFrameworkCore;

namespace Carina.Infrastructure.Persistence.Repositories;

public sealed class LogSettingsRepository(CarinaDbContext context) : ILogSettingsRepository
{
    public async Task<LogSettings?> ReadAsync(CancellationToken cancellationToken)
        => await context.Set<LogSettings>()
            .AsNoTracking()
            .FirstOrDefaultAsync(row => row.Id == LogSettings.TheOnlyRow, cancellationToken);

    public async Task SaveAsync(LogSettings settings, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(settings);

        await context.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO log_settings (id, retention_days)
            VALUES ({settings.Id}, {settings.RetentionDays})
            ON CONFLICT (id) DO UPDATE SET retention_days = excluded.retention_days
            """,
            cancellationToken);
    }

    public async Task SaveDriverPositionAsync(DriverLogPosition position, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(position);

        await context.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO log_settings (id, driver_boot_id, driver_seq)
            VALUES ({LogSettings.TheOnlyRow}, {position.BootId}, {position.Seq})
            ON CONFLICT (id) DO UPDATE SET driver_boot_id = excluded.driver_boot_id, driver_seq = excluded.driver_seq
            """,
            cancellationToken);
    }

    public async Task SaveDriverEarlierPositionAsync(DriverLogPosition position, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(position);

        await context.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO log_settings (id, driver_earlier_boot_id, driver_earlier_seq)
            VALUES ({LogSettings.TheOnlyRow}, {position.BootId}, {position.Seq})
            ON CONFLICT (id) DO UPDATE SET driver_earlier_boot_id = excluded.driver_earlier_boot_id, driver_earlier_seq = excluded.driver_earlier_seq
            """,
            cancellationToken);
    }
}
