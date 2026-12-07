using Carina.Domain.Logs;

namespace Carina.TestSupport;

public sealed class HeldLogLines : ILogLineRepository
{
    private readonly Lock gate = new();

    private readonly List<LogLine> held = [];

    private readonly List<IReadOnlyList<LogLine>> writes = [];

    private readonly List<DateTime> forgettings = [];

    public bool Refusing { get; set; }

    public Func<IReadOnlyList<LogLine>, Exception?>? Refusal { get; set; }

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

            if (Refusal?.Invoke(lines) is { } refusal)
            {
                throw refusal;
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

    public Task<IReadOnlyList<LogLine>> ListAsync(
        LogLineSelection selection,
        long? before,
        long? after,
        int take,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(selection);

        lock (gate)
        {
            IEnumerable<LogLine> kept = Selected(selection)
                .Where(line => before is not { } older || line.Id < older)
                .Where(line => after is not { } newer || line.Id > newer);

            IReadOnlyList<LogLine> listed = after is not null && before is null
                ? [.. kept.OrderBy(line => line.Id).Take(take).Reverse()]
                : [.. kept.OrderByDescending(line => line.Id).Take(take)];

            return Task.FromResult(listed);
        }
    }

    public Task<long> CountAsync(LogLineSelection selection, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(selection);

        lock (gate)
        {
            return Task.FromResult(Selected(selection).LongCount());
        }
    }

    public Task<LogLineTally> TallySinceAsync(DateTime since, CancellationToken cancellationToken)
    {
        lock (gate)
        {
            LogLine[] recent = [.. held.Where(line => line.WrittenAt >= since)];

            return Task.FromResult(new LogLineTally(
                recent.LongCount(line => line.Level is LogLevel.Error or LogLevel.Critical),
                recent.LongCount(line => line.Level is LogLevel.Warning)));
        }
    }

    private LogLine[] Selected(LogLineSelection selection)
        =>
        [
            .. held
                .Where(line => selection.Source is not { } source || line.Source == source)
                .Where(line => selection.Levels.Count is 0 || selection.Levels.Contains(line.Level))
                .Where(line => selection.Text is not { } text
                    || line.Message.Contains(text, StringComparison.OrdinalIgnoreCase)
                    || line.Category.Contains(text, StringComparison.OrdinalIgnoreCase))
                .Where(line => selection.NamingAny is not { } named || (line.Subjects ?? []).Any(named.Contains)),
        ];
}
