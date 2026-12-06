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
}
