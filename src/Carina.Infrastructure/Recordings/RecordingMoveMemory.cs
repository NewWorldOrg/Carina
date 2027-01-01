using Carina.Domain.Recordings;

namespace Carina.Infrastructure.Recordings;

public sealed class RecordingMoveMemory
{
    private readonly Lock gate = new();

    private readonly Dictionary<RecordingId, RecordingMove> asked = [];

    private readonly Dictionary<RecordingId, DateTimeOffset> putBackAt = [];

    private readonly Dictionary<(OutputRoot From, OutputRoot To), DateTimeOffset> turnedAwayAt = [];

    public bool WasAsked(RecordingMove copying)
    {
        ArgumentNullException.ThrowIfNull(copying);

        lock (gate)
        {
            return asked.TryGetValue(copying.RecordingId, out RecordingMove? known)
                && known.From.Equals(copying.From)
                && known.To.Equals(copying.To);
        }
    }

    public void Asked(RecordingMove copying)
    {
        ArgumentNullException.ThrowIfNull(copying);

        lock (gate)
        {
            asked[copying.RecordingId] = copying;
        }
    }

    public void NoLongerCopied(RecordingId recording)
    {
        ArgumentNullException.ThrowIfNull(recording);

        lock (gate)
        {
            asked.Remove(recording);
        }
    }

    public void PutBack(RecordingId recording, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(recording);

        lock (gate)
        {
            asked.Remove(recording);
            putBackAt[recording] = at;
        }
    }

    public bool IsResting(RecordingId recording, DateTimeOffset now, TimeSpan rest)
    {
        ArgumentNullException.ThrowIfNull(recording);

        lock (gate)
        {
            return putBackAt.TryGetValue(recording, out DateTimeOffset at) && now - at < rest;
        }
    }

    public void TurnedAway(RecordingMove row, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(row);

        lock (gate)
        {
            turnedAwayAt[DisksOf(row)] = at;
        }
    }

    public void TookACopy(RecordingMove row)
    {
        ArgumentNullException.ThrowIfNull(row);

        lock (gate)
        {
            turnedAwayAt.Remove(DisksOf(row));
        }
    }

    public bool WasTurnedAway(RecordingMove row)
    {
        ArgumentNullException.ThrowIfNull(row);

        lock (gate)
        {
            return turnedAwayAt.ContainsKey(DisksOf(row));
        }
    }

    public bool LetsItsDisksRest(RecordingMove row, DateTimeOffset now, TimeSpan rest)
    {
        ArgumentNullException.ThrowIfNull(row);

        lock (gate)
        {
            return turnedAwayAt.TryGetValue(DisksOf(row), out DateTimeOffset at) && now - at < rest;
        }
    }

    public void KeepOnly(IReadOnlyCollection<RecordingMove> underWay)
    {
        ArgumentNullException.ThrowIfNull(underWay);

        HashSet<RecordingId> moving = [.. underWay.Select(row => row.RecordingId)];
        HashSet<(OutputRoot From, OutputRoot To)> disks = [.. underWay.Select(DisksOf)];

        lock (gate)
        {
            foreach (RecordingId gone in asked.Keys.Concat(putBackAt.Keys).Where(known => !moving.Contains(known)).ToArray())
            {
                asked.Remove(gone);
                putBackAt.Remove(gone);
            }

            foreach ((OutputRoot From, OutputRoot To) gone in turnedAwayAt.Keys.Where(known => !disks.Contains(known)).ToArray())
            {
                turnedAwayAt.Remove(gone);
            }
        }
    }

    private static (OutputRoot From, OutputRoot To) DisksOf(RecordingMove row) => (row.From, row.To);
}
