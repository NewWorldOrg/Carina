namespace Carina.Domain.Logs;

public interface ILogLineRepository
{
    Task AddAsync(IReadOnlyList<LogLine> lines, CancellationToken cancellationToken);

    Task<int> ForgetWrittenBeforeAsync(DateTime before, CancellationToken cancellationToken);

    Task<IReadOnlyList<LogLine>> ListAsync(
        LogLineSelection selection,
        long? before,
        long? after,
        int take,
        CancellationToken cancellationToken);

    IAsyncEnumerable<LogLine> ReadOldestFirstAsync(LogLineSelection selection, CancellationToken cancellationToken);

    Task<LogLineMeasure> MeasureAsync(LogLineSelection selection, CancellationToken cancellationToken);

    Task<IReadOnlyList<LogSubject>> SubjectsAsync(LogLineSelection selection, CancellationToken cancellationToken);

    Task<LogLineTally> TallySinceAsync(DateTime since, CancellationToken cancellationToken);
}
