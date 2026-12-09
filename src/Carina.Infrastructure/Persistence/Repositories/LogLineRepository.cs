using System.Runtime.CompilerServices;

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

        if (after is { } newer)
        {
            query = query.Where(line => line.Id > newer);
        }

        if (before is { } older)
        {
            return await OlderThanAsync(query, older, take, cancellationToken);
        }

        if (after is null)
        {
            return await NewestFirst(query).Take(take).ToListAsync(cancellationToken);
        }

        List<LogLine> nearest = await query.OrderBy(line => line.Id).Take(take).ToListAsync(cancellationToken);

        return [.. nearest.OrderByDescending(line => line.WrittenAt).ThenByDescending(line => line.Id)];
    }

    public async IAsyncEnumerable<LogLine> ReadOldestFirstAsync(
        LogLineSelection selection,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(selection);

        IAsyncEnumerable<LogLine> read = Selected(selection)
            .OrderBy(line => line.WrittenAt)
            .ThenBy(line => line.Id)
            .AsAsyncEnumerable();

        await foreach (LogLine line in read.WithCancellation(cancellationToken))
        {
            yield return line;
        }
    }

    public async Task<LogLineMeasure> MeasureAsync(LogLineSelection selection, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(selection);

        LogLineMeasure? measured = await Selected(selection)
            .GroupBy(_ => 1)
            .Select(chosen => new LogLineMeasure(
                chosen.LongCount(),
                chosen.Sum(line => (long)StoredBytes.Of(line.Category)
                    + StoredBytes.Of(line.Message)
                    + StoredBytes.Of(line.Exception ?? string.Empty)
                    + EF.Property<long>(line, LogLineConfiguration.IndentBytes)),
                chosen.Max(line => line.Id),
                chosen.Min(line => (DateTime?)line.WrittenAt),
                chosen.Max(line => (DateTime?)line.WrittenAt)))
            .SingleOrDefaultAsync(cancellationToken);

        return measured ?? LogLineMeasure.None;
    }

    public async Task<IReadOnlyList<LogSubject>> SubjectsAsync(LogLineSelection selection, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(selection);

        List<IReadOnlyList<LogSubject>?> named = await Selected(selection)
            .Where(line => line.Subjects != null)
            .Select(line => line.Subjects)
            .Distinct()
            .ToListAsync(cancellationToken);

        return [.. named.SelectMany(subjects => subjects ?? []).Distinct()];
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

    private async Task<IReadOnlyList<LogLine>> OlderThanAsync(
        IQueryable<LogLine> query,
        long older,
        int take,
        CancellationToken cancellationToken)
    {
        DateTime? writtenAt = await context.Set<LogLine>()
            .Where(line => line.Id == older)
            .Select(line => (DateTime?)line.WrittenAt)
            .SingleOrDefaultAsync(cancellationToken);

        if (writtenAt is not { } at)
        {
            return [];
        }

        return await NewestFirst(query.Where(line => EF.Functions.LessThan(
                ValueTuple.Create(line.WrittenAt, line.Id),
                ValueTuple.Create(at, older))))
            .Take(take)
            .ToListAsync(cancellationToken);
    }

    private static IQueryable<LogLine> NewestFirst(IQueryable<LogLine> query)
        => query.OrderByDescending(line => line.WrittenAt).ThenByDescending(line => line.Id);

    private IQueryable<LogLine> Selected(LogLineSelection selection)
    {
        IQueryable<LogLine> query = selection.Within is null && selection.Naming is null
            ? context.Set<LogLine>().AsNoTracking()
            : WithinOrNaming(selection.Within ?? [], selection.Naming ?? []).AsNoTracking();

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

        return Timed(query, selection);
    }

    private static IQueryable<LogLine> Timed(IQueryable<LogLine> query, LogLineSelection selection)
    {
        if (selection.From is { } from)
        {
            query = query.Where(line => line.WrittenAt >= from);
        }

        if (selection.To is { } to)
        {
            query = query.Where(line => line.WrittenAt <= to);
        }

        return selection.UpTo is { } last ? query.Where(line => line.Id <= last) : query;
    }

    private IQueryable<LogLine> WithinOrNaming(IReadOnlyList<LogWindow> windows, IReadOnlyList<LogSubject> naming)
    {
        NpgsqlParameter[] given =
        [
            .. windows.SelectMany((window, index) => new[]
            {
                new NpgsqlParameter($"from{index}", NpgsqlDbType.TimestampTz) { Value = window.From },
                new NpgsqlParameter($"to{index}", NpgsqlDbType.TimestampTz) { Value = window.To },
            }),
            .. naming.Select((subject, index) => new NpgsqlParameter($"subject{index}", NpgsqlDbType.Jsonb)
            {
                Value = LogVocabulary.Written([subject]),
            }),
        ];
        string[] kept =
        [
            .. windows.Select((_, index) => $"(written_at >= @from{index} AND written_at <= @to{index})"),
            .. naming.Select((_, index) => $"subjects @> @subject{index}"),
        ];
        string sql = $"SELECT * FROM {LogLineConfiguration.TableName} WHERE "
            + (kept.Length is 0 ? "false" : string.Join(" OR ", kept));

        return context.Set<LogLine>().FromSqlRaw(sql, [.. given]);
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
