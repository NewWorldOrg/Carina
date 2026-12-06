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
