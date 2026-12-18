using Carina.Domain.Encodings;

using Microsoft.EntityFrameworkCore;

namespace Carina.Infrastructure.Persistence.Repositories;

public sealed class EncodeAutoRunRepository(CarinaDbContext context) : IEncodeAutoRunRepository
{
    public const long WriterLock = 5_243_197_610_107;

    private static readonly string TakeTurnSql = $"SELECT pg_advisory_xact_lock({WriterLock})";

    public async Task TakeTurnAsync(CancellationToken cancellationToken)
        => await context.Database.ExecuteSqlRawAsync(TakeTurnSql, cancellationToken);

    public async Task<EncodeAutoRun?> ReadAsync(CancellationToken cancellationToken)
        => await context.Set<EncodeAutoRun>()
            .AsNoTracking()
            .FirstOrDefaultAsync(row => row.Id == EncodeAutoRun.TheOnlyRow, cancellationToken);

    public async Task SaveAsync(EncodeAutoRun autoRun, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(autoRun);

        string? codec = autoRun.Codec?.ToString();
        string? encoder = autoRun.Encoder?.ToString();
        string? resolution = autoRun.Resolution?.ToString();
        string? deinterlace = autoRun.Deinterlace?.ToString();
        string? outputRoot = autoRun.OutputRoot?.Value;

        await context.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO encode_auto_run (
                id,
                automatically,
                most_cores,
                codec,
                encoder,
                resolution,
                deinterlace,
                output_root,
                updated_at)
            VALUES (
                {autoRun.Id},
                {autoRun.Automatically},
                {autoRun.MostCores},
                {codec},
                {encoder},
                {resolution},
                {deinterlace},
                {outputRoot},
                {autoRun.UpdatedAt})
            ON CONFLICT (id) DO UPDATE SET
                automatically = excluded.automatically,
                most_cores = excluded.most_cores,
                codec = excluded.codec,
                encoder = excluded.encoder,
                resolution = excluded.resolution,
                deinterlace = excluded.deinterlace,
                output_root = excluded.output_root,
                updated_at = excluded.updated_at
            """,
            cancellationToken);
    }
}
