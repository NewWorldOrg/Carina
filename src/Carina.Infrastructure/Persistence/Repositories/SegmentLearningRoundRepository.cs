using Carina.Domain.Segments;
using Carina.Infrastructure.Persistence.Configurations;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Carina.Infrastructure.Persistence.Repositories;

public sealed class SegmentLearningRoundRepository(CarinaDbContext context) : ISegmentLearningRoundRepository
{
    public const long RoundLock = 5_243_197_610_108;

    private static readonly string TryTurnSql = $"SELECT pg_try_advisory_xact_lock({RoundLock}) AS \"Value\"";

    public async Task<bool> TakenAsync(DateOnly day, CancellationToken cancellationToken)
        => await context.Set<SegmentLearningRound>().AsNoTracking().AnyAsync(round => round.Day == day, cancellationToken);

    public async Task<bool> TakeAsync(SegmentLearningRound round, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(round);

        DateOnly day = round.Day;
        DateTime takenAt = round.TakenAt;
        string outcome = round.Outcome.ToString();
        int? version = round.Version;
        string? figures = round.Figures is { } measured ? SegmentJson.Written(measured) : null;

        return await context.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO segment_learning_round (day, taken_at, outcome, version, figures)
            VALUES ({day}::date, {takenAt}::timestamptz, {outcome}::varchar, {version}::integer, {figures}::jsonb)
            ON CONFLICT (day) DO NOTHING
            """,
            cancellationToken) is 1;
    }

    public async Task<DateTime?> LastReadAsync(CancellationToken cancellationToken)
        => await context.Set<SegmentLearningRound>()
            .AsNoTracking()
            .Where(round => round.Outcome != SegmentTrainingOutcome.NothingNew && round.Outcome != SegmentTrainingOutcome.Failed)
            .MaxAsync(round => (DateTime?)round.TakenAt, cancellationToken);

    public async Task<LearningFigures?> LatestFiguresAsync(CancellationToken cancellationToken)
        => (await context.Set<SegmentLearningRound>()
            .AsNoTracking()
            .Where(round => round.Figures != null)
            .OrderByDescending(round => round.Day)
            .FirstOrDefaultAsync(cancellationToken))?.Figures;

    public async Task<IAsyncDisposable?> HoldAsync(CancellationToken cancellationToken)
    {
        IDbContextTransaction transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        try
        {
            if (await context.Database.SqlQueryRaw<bool>(TryTurnSql).SingleAsync(cancellationToken))
            {
                return transaction;
            }
        }
        catch
        {
            await transaction.DisposeAsync();

            throw;
        }

        await transaction.DisposeAsync();

        return null;
    }
}
