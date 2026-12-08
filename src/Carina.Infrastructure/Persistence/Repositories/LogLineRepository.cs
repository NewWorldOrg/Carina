using System.Linq.Expressions;
using System.Runtime.CompilerServices;

using Carina.Domain.Library;
using Carina.Domain.Logs;

using Microsoft.EntityFrameworkCore;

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
                    + StoredBytes.Of(line.Exception ?? string.Empty)),
                chosen.Max(line => line.Id)))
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

    private IQueryable<LogLine> Selected(LogLineSelection selection)
    {
        IQueryable<LogLine> query = context.Set<LogLine>().AsNoTracking();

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

        if (selection.Within is { } windows)
        {
            query = query.Where(WrittenWithin(windows));
        }

        return selection.UpTo is { } last ? query.Where(line => line.Id <= last) : query;
    }

    private static Expression<Func<LogLine, bool>> WrittenWithin(IReadOnlyList<LogWindow> windows)
    {
        ParameterExpression line = Expression.Parameter(typeof(LogLine), "line");
        MemberExpression writtenAt = Expression.Property(line, nameof(LogLine.WrittenAt));
        Expression within = windows
            .Select(window => (Expression)Expression.AndAlso(
                Expression.GreaterThanOrEqual(writtenAt, Expression.Constant(window.From)),
                Expression.LessThanOrEqual(writtenAt, Expression.Constant(window.To))))
            .DefaultIfEmpty(Expression.Constant(false))
            .Aggregate(Expression.OrElse);

        return Expression.Lambda<Func<LogLine, bool>>(within, line);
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
