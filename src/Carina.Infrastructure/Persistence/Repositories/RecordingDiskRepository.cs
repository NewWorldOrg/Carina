using Carina.Domain.Recordings;

using Microsoft.EntityFrameworkCore;

namespace Carina.Infrastructure.Persistence.Repositories;

public sealed class RecordingDiskRepository(CarinaDbContext context) : IRecordingDiskRepository
{
    public const long WriterLock = 5_243_197_610_109;

    private static readonly string TakeTurnSql = $"SELECT pg_advisory_xact_lock({WriterLock})";

    public async Task TakeTurnAsync(CancellationToken cancellationToken)
        => await context.Database.ExecuteSqlRawAsync(TakeTurnSql, cancellationToken);

    public async Task<IReadOnlyList<RecordingDisk>> ListAsync(CancellationToken cancellationToken)
        => await context.Set<RecordingDisk>()
            .AsNoTracking()
            .OrderBy(disk => disk.Name)
            .ToListAsync(cancellationToken);

    public async Task SaveAsync(IReadOnlyList<RecordingDisk> disks, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(disks);

        foreach (RecordingDisk disk in disks)
        {
            string name = disk.Name.Value;
            string? folder = disk.Folder?.Value;

            await context.Database.ExecuteSqlInterpolatedAsync(
                $"""
                INSERT INTO recording_disk (name, folder, in_use, fixed, changed_at)
                VALUES ({name}, {folder}, {disk.InUse}, {disk.Fixed}, {disk.ChangedAt})
                ON CONFLICT (name) DO UPDATE SET
                    folder = excluded.folder,
                    in_use = excluded.in_use,
                    fixed = excluded.fixed,
                    changed_at = excluded.changed_at
                """,
                cancellationToken);
        }
    }

    public async Task<IReadOnlyList<DiskTally>> TallyAsync(CancellationToken cancellationToken)
        => await context.Set<Recording>()
            .AsNoTracking()
            .GroupBy(recording => recording.OutputRoot)
            .Select(onDisk => new DiskTally(
                onDisk.Key,
                onDisk.Count(),
                onDisk.Sum(recording => recording.FileSizeObserved ?? 0),
                onDisk.Count(recording => recording.Outcome == null)))
            .ToListAsync(cancellationToken);
}
