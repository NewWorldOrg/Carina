using Carina.Domain.Logs;

namespace Carina.TestSupport;

public sealed class UnansweringLogLines : ILogLineRepository
{
    private readonly TaskCompletionSource never = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task AddAsync(IReadOnlyList<LogLine> lines, CancellationToken cancellationToken) => never.Task;

    public Task<int> ForgetWrittenBeforeAsync(DateTime before, CancellationToken cancellationToken)
        => throw new NotSupportedException();

    public Task<IReadOnlyList<LogLine>> ListAsync(
        LogLineSelection selection,
        long? before,
        long? after,
        int take,
        CancellationToken cancellationToken)
        => throw new NotSupportedException();

    public Task<long> CountAsync(LogLineSelection selection, CancellationToken cancellationToken)
        => throw new NotSupportedException();

    public Task<LogLineTally> TallySinceAsync(DateTime since, CancellationToken cancellationToken)
        => throw new NotSupportedException();
}
