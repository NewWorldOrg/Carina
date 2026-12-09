using System.Runtime.CompilerServices;
using System.Text;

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

    public int? ReadingFailsAfter { get; set; }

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
            LogLine? cursor = before is { } older ? held.Find(line => line.Id == older) : null;

            if (before is not null && cursor is null)
            {
                return Task.FromResult<IReadOnlyList<LogLine>>([]);
            }

            IEnumerable<LogLine> kept = Selected(selection)
                .Where(line => cursor is null || IsOlder(line, cursor))
                .Where(line => after is not { } newer || line.Id > newer);

            IEnumerable<LogLine> chosen = after is not null && before is null
                ? kept.OrderBy(line => line.Id).Take(take)
                : NewestFirst(kept).Take(take);

            return Task.FromResult<IReadOnlyList<LogLine>>([.. NewestFirst(chosen)]);
        }
    }

    public async IAsyncEnumerable<LogLine> ReadOldestFirstAsync(
        LogLineSelection selection,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(selection);

        LogLine[] read;

        lock (gate)
        {
            read = [.. Selected(selection).OrderBy(line => line.WrittenAt).ThenBy(line => line.Id)];
        }

        foreach ((LogLine line, int index) in read.Select((line, index) => (line, index)))
        {
            await Task.Yield();
            cancellationToken.ThrowIfCancellationRequested();
            FailIfToldAt(index);

            yield return line;
        }
    }

    public Task<LogLineMeasure> MeasureAsync(LogLineSelection selection, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(selection);

        lock (gate)
        {
            LogLine[] chosen = Selected(selection);

            return Task.FromResult(chosen.Length is 0
                ? LogLineMeasure.None
                : new LogLineMeasure(
                    chosen.LongLength,
                    chosen.Sum(Bytes),
                    chosen.Max(line => line.Id),
                    chosen.Min(line => line.WrittenAt),
                    chosen.Max(line => line.WrittenAt)));
        }
    }

    public Task<IReadOnlyList<LogSubject>> SubjectsAsync(LogLineSelection selection, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(selection);

        lock (gate)
        {
            IReadOnlyList<LogSubject> named = [.. Selected(selection).SelectMany(line => line.Subjects ?? []).Distinct()];

            return Task.FromResult(named);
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
                .Where(line => selection.From is not { } from || line.WrittenAt >= from)
                .Where(line => selection.To is not { } to || line.WrittenAt <= to)
                .Where(line => IsWithinOrNaming(line, selection))
                .Where(line => selection.UpTo is not { } last || line.Id <= last),
        ];

    private void FailIfToldAt(int index)
    {
        if (index == ReadingFailsAfter)
        {
            throw new InvalidOperationException("The made-up store fell over while the lines were read.");
        }
    }

    private static bool IsOlder(LogLine line, LogLine than)
        => line.WrittenAt < than.WrittenAt || (line.WrittenAt == than.WrittenAt && line.Id < than.Id);

    private static IOrderedEnumerable<LogLine> NewestFirst(IEnumerable<LogLine> lines)
        => lines.OrderByDescending(line => line.WrittenAt).ThenByDescending(line => line.Id);

    private static bool IsWithinOrNaming(LogLine line, LogLineSelection selection)
        => (selection.Within is null && selection.Naming is null)
            || (selection.Within ?? []).Any(window => window.Holds(line.WrittenAt))
            || (selection.Naming ?? []).Any(subject => line.Subjects?.Contains(subject) is true);

    private static long Bytes(LogLine line)
        => Encoding.UTF8.GetByteCount(line.Category)
            + Encoding.UTF8.GetByteCount(line.Message)
            + Encoding.UTF8.GetByteCount(line.Exception ?? string.Empty)
            + LogExportSize.IndentsOf(line.Message, line.Exception);
}
