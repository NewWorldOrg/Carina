using System.Collections.Concurrent;

using Carina.Domain.Recordings;

namespace Carina.Infrastructure.Recordings;

public readonly record struct BoundedRead<T>(bool Answered, T? Value);

public sealed class BoundedDiskReads(TimeProvider timeProvider)
{
    public static readonly TimeSpan Longest = TimeSpan.FromSeconds(8);

    private readonly ConcurrentDictionary<string, Task> unfinished = new(StringComparer.Ordinal);

    public Task<BoundedRead<T>> ReadAsync<T>(OutputRoot disk, Func<T> read, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(disk);

        return ReadAsync(disk.Value, read, cancellationToken);
    }

    public async Task<BoundedRead<T>> ReadAsync<T>(string disk, Func<T> read, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(disk);
        ArgumentNullException.ThrowIfNull(read);
        cancellationToken.ThrowIfCancellationRequested();

        if (unfinished.TryGetValue(disk, out Task? earlier) && !earlier.IsCompleted)
        {
            return default;
        }

        Task<T> reading = Task.Run(read, CancellationToken.None);

        try
        {
            return new BoundedRead<T>(true, await reading.WaitAsync(Longest, timeProvider, cancellationToken));
        }
        catch (TimeoutException)
        {
            return default;
        }
        finally
        {
            Keep(disk, reading);
        }
    }

    private void Keep(string disk, Task reading)
    {
        if (reading.IsCompleted)
        {
            unfinished.TryRemove(disk, out _);

            return;
        }

        unfinished[disk] = reading;
        reading.ContinueWith(
            static ended => _ = ended.Exception,
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }
}
