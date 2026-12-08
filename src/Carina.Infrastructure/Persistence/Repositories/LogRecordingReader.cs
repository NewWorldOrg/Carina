using Carina.Domain.Logs;
using Carina.Domain.Recordings;

using Microsoft.EntityFrameworkCore;

namespace Carina.Infrastructure.Persistence.Repositories;

public sealed class LogRecordingReader(CarinaDbContext context) : ILogRecordingReader
{
    public async Task<LogRecordingTimes?> FindAsync(RecordingId recording, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(recording);

        return await context.Set<Recording>()
            .AsNoTracking()
            .Where(held => held.Id == recording)
            .Select(held => new LogRecordingTimes(held.SnapshotName, held.StartedAtActual, held.StoppedAtActual))
            .SingleOrDefaultAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<string>> NamesBetweenAsync(DateTime? from, DateTime? to, CancellationToken cancellationToken)
    {
        IQueryable<Recording> overlapping = context.Set<Recording>().AsNoTracking();

        if (to is { } last)
        {
            overlapping = overlapping.Where(held => held.StartedAtActual <= last);
        }

        if (from is { } first)
        {
            overlapping = overlapping.Where(held => held.StoppedAtActual == null || held.StoppedAtActual >= first);
        }

        return await overlapping.Select(held => held.SnapshotName).Distinct().ToListAsync(cancellationToken);
    }
}
