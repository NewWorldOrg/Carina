namespace Carina.Domain.Logs;

public interface ILogLineRepository
{
    Task AddAsync(IReadOnlyList<LogLine> lines, CancellationToken cancellationToken);

    Task<int> ForgetWrittenBeforeAsync(DateTime before, CancellationToken cancellationToken);
}
