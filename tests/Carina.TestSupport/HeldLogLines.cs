using Carina.Domain.Logs;

namespace Carina.TestSupport;

public sealed class HeldLogLines : ILogLineRepository
{
    private readonly Lock gate = new();

    private readonly List<LogLine> held = [];

    private readonly List<IReadOnlyList<LogLine>> writes = [];

    private readonly List<DateTime> forgettings = [];

    public bool Refusing { get; set; }

    public int Attempts { get; private set; }

    public IReadOnlyList<LogLine> Held
    {
        get
        {
            lock (gate)
            {
                return [.. held];
            }
        }
    }

    public IReadOnlyList<IReadOnlyList<LogLine>> Writes
    {
        get
        {
            lock (gate)
            {
                return [.. writes];
            }
        }
    }

    public IReadOnlyList<DateTime> Forgettings
    {
        get
        {
            lock (gate)
            {
                return [.. forgettings];
            }
        }
    }

    public void Hold(params LogLine[] lines)
    {
        lock (gate)
        {
            held.AddRange(lines);
        }
    }

    public Task AddAsync(IReadOnlyList<LogLine> lines, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lines);

        lock (gate)
        {
            Attempts++;

            if (Refusing)
            {
                throw new InvalidOperationException("The made-up store refuses to be written.");
            }

            writes.Add([.. lines]);
            held.AddRange(lines);
        }

        return Task.CompletedTask;
    }

    public Task<int> ForgetWrittenBeforeAsync(DateTime before, CancellationToken cancellationToken)
    {
        lock (gate)
        {
            forgettings.Add(before);

            return Task.FromResult(held.RemoveAll(line => line.WrittenAt < before));
        }
    }
}
