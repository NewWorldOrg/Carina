using Carina.Domain.Library;
using Carina.Domain.Logs;
using Carina.Infrastructure.Persistence.Configurations;

using Microsoft.EntityFrameworkCore;

using Npgsql;

using NpgsqlTypes;

namespace Carina.Infrastructure.Persistence.Repositories;

public sealed class LogLineRepository(CarinaDbContext context) : ILogLineRepository
{
    public async Task AddAsync(IReadOnlyList<LogLine> lines, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lines);

        if (lines.Count is 0)
        {
            return;
        }

        context.Set<LogLine>().AddRange(lines.Select(Unnumbered));
        await context.SaveChangesAsync(cancellationToken);
        context.ChangeTracker.Clear();
    }

    public async Task<int> ForgetWrittenBeforeAsync(DateTime before, CancellationToken cancellationToken)
        => await context.Set<LogLine>()
            .Where(line => line.WrittenAt < before)
            .ExecuteDeleteAsync(cancellationToken);

    public async Task<IReadOnlyList<LogLine>> ListAsync(
        LogLineSelection selection,
        long? before,
        long? after,
        int take,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(selection);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(take);

        IQueryable<LogLine> query = Selected(selection);

        if (before is { } older)
        {
            query = query.Where(line => line.Id < older);
        }

        if (after is not { } newer)
        {
            return await query.OrderByDescending(line => line.Id).Take(take).ToListAsync(cancellationToken);
        }

        query = query.Where(line => line.Id > newer);

        if (before is not null)
        {
            return await query.OrderByDescending(line => line.Id).Take(take).ToListAsync(cancellationToken);
        }

        List<LogLine> nearest = await query.OrderBy(line => line.Id).Take(take).ToListAsync(cancellationToken);
        nearest.Reverse();

        return nearest;
    }

    public async Task<long> CountAsync(LogLineSelection selection, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(selection);

        return await Selected(selection).LongCountAsync(cancellationToken);
    }

    public async Task<LogLineTally> TallySinceAsync(DateTime since, CancellationToken cancellationToken)
    {
        LogLevel[] counted = [LogLevel.Warning, LogLevel.Error, LogLevel.Critical];

        var tallied = await context.Set<LogLine>()
            .Where(line => line.WrittenAt >= since && counted.Contains(line.Level))
            .GroupBy(line => line.Level)
            .Select(group => new { Level = group.Key, Count = group.LongCount() })
            .ToListAsync(cancellationToken);

        return new LogLineTally(
            tallied.Where(level => level.Level is LogLevel.Error or LogLevel.Critical).Sum(level => level.Count),
            tallied.Where(level => level.Level is LogLevel.Warning).Sum(level => level.Count));
    }

    private IQueryable<LogLine> Selected(LogLineSelection selection)
    {
        IQueryable<LogLine> query = selection.NamingAny is { } subjects ? Naming(subjects) : context.Set<LogLine>();

        if (selection.Source is { } source)
        {
            query = query.Where(line => line.Source == source);
        }

        if (selection.Levels is { Count: > 0 } levels)
        {
            LogLevel[] kept = [.. levels];
            query = query.Where(line => kept.Contains(line.Level));
        }

        if (selection.Text is { } text)
        {
            string pattern = RecordingSearchPattern.Containing(text);
            query = query.Where(line => EF.Functions.ILike(line.Message, pattern, RecordingSearchPattern.Escape)
                || EF.Functions.ILike(line.Category, pattern, RecordingSearchPattern.Escape));
        }

        return query.AsNoTracking();
    }

    private IQueryable<LogLine> Naming(IReadOnlyList<LogSubject> subjects)
    {
        if (subjects.Count is 0)
        {
            return context.Set<LogLine>().Where(_ => false);
        }

        NpgsqlParameter[] named =
        [
            .. subjects.Select((subject, index) => new NpgsqlParameter($"subject{index}", NpgsqlDbType.Jsonb)
            {
                Value = LogVocabulary.Written([subject]),
            }),
        ];
        string sql = $"SELECT * FROM {LogLineConfiguration.TableName} WHERE "
            + string.Join(" OR ", named.Select(parameter => $"subjects @> @{parameter.ParameterName}"));

        return context.Set<LogLine>().FromSqlRaw(sql, [.. named]);
    }

    private static LogLine Unnumbered(LogLine line)
        => LogLine.Rehydrate(
            0,
            line.WrittenAt,
            line.Source,
            line.Level,
            line.Category,
            line.Message,
            line.Exception,
            line.Subjects);
}
