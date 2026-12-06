using Carina.Domain.Logs;

namespace Carina.Infrastructure.Logs;

public sealed class LogLineBuffer
{
    public const int Capacity = 10_000;

    public const int BatchSize = 200;

    private readonly Lock gate = new();

    private readonly LinkedList<LogLine> held = new();

    private long dropped;

    private TaskCompletionSource filled = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public int Count
    {
        get
        {
            lock (gate)
            {
                return held.Count;
            }
        }
    }

    public long Dropped
    {
        get
        {
            lock (gate)
            {
                return dropped;
            }
        }
    }

    public Task Filled
    {
        get
        {
            lock (gate)
            {
                if (held.Count >= BatchSize)
                {
                    return Task.CompletedTask;
                }

                if (filled.Task.IsCompleted)
                {
                    filled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                }

                return filled.Task;
            }
        }
    }

    public void Hold(LogLine line)
    {
        ArgumentNullException.ThrowIfNull(line);

        lock (gate)
        {
            held.AddLast(line);
            DropTheOldest();

            if (held.Count >= BatchSize)
            {
                filled.TrySetResult();
            }
        }
    }

    public IReadOnlyList<LogLine> Take(int most)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(most);

        lock (gate)
        {
            List<LogLine> taken = [];

            while (taken.Count < most && held.First is { } oldest)
            {
                taken.Add(oldest.Value);
                held.RemoveFirst();
            }

            return taken;
        }
    }

    public void PutBack(IReadOnlyList<LogLine> taken, long droppedWithThem)
    {
        ArgumentNullException.ThrowIfNull(taken);
        ArgumentOutOfRangeException.ThrowIfNegative(droppedWithThem);

        lock (gate)
        {
            for (int index = taken.Count - 1; index >= 0; index--)
            {
                held.AddFirst(taken[index]);
            }

            dropped += droppedWithThem;
            DropTheOldest();
        }
    }

    public long TakeDropped()
    {
        lock (gate)
        {
            long counted = dropped;
            dropped = 0;

            return counted;
        }
    }

    private void DropTheOldest()
    {
        while (held.Count > Capacity)
        {
            held.RemoveFirst();
            dropped++;
        }
    }
}
