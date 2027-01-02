using Carina.Domain.Recordings;

namespace Carina.Infrastructure.Recordings;

public sealed class RecordingMoveMemory
{
    private readonly Lock gate = new();

    private readonly Dictionary<RecordingId, RecordingMove> asked = [];

    private readonly Dictionary<RecordingId, Rest> putBackAt = [];

    private readonly Dictionary<(OutputRoot From, OutputRoot To), Rest> turnedAwayAt = [];

    private readonly Dictionary<RecordingId, DateTimeOffset> lastTurnedAway = [];

    private readonly HashSet<RecordingId> oldFileStays = [];

    private readonly Dictionary<RecordingId, DateTimeOffset> withoutEitherDisk = [];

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

    public void MovedOn(RecordingId recording)
    {
        ArgumentNullException.ThrowIfNull(recording);

        lock (gate)
        {
            asked.Remove(recording);
            oldFileStays.Remove(recording);
            withoutEitherDisk.Remove(recording);
        }
    }

    public void HeardOfTheOldFile(RecordingId recording, SourceReading answer)
    {
        ArgumentNullException.ThrowIfNull(recording);
        ArgumentNullException.ThrowIfNull(answer);

        lock (gate)
        {
            oldFileStays.Remove(recording);

            if (MoveReadings.TheOldFileStays(answer))
            {
                oldFileStays.Add(recording);
            }

            if (answer.Standing is not SourceStanding.DiskAway)
            {
                withoutEitherDisk.Remove(recording);
            }
        }
    }

    public bool TheOldFileStays(RecordingId recording)
    {
        ArgumentNullException.ThrowIfNull(recording);

        lock (gate)
        {
            return oldFileStays.Contains(recording);
        }
    }

    public TimeSpan WithoutEitherDiskFor(RecordingId recording, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(recording);

        lock (gate)
        {
            if (withoutEitherDisk.TryGetValue(recording, out DateTimeOffset since))
            {
                return now - since;
            }

            withoutEitherDisk[recording] = now;

            return TimeSpan.Zero;
        }
    }

    public void FoundADisk(RecordingId recording)
    {
        ArgumentNullException.ThrowIfNull(recording);

        lock (gate)
        {
            withoutEitherDisk.Remove(recording);
        }
    }

    public void PutBack(RecordingId recording, MoveHold why, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(recording);

        lock (gate)
        {
            asked.Remove(recording);
            putBackAt[recording] = new Rest(why, at);
        }
    }

    public MoveHold? WhyItRests(RecordingMove row, DateTimeOffset now, TimeSpan rest)
    {
        ArgumentNullException.ThrowIfNull(row);

        lock (gate)
        {
            if (turnedAwayAt.TryGetValue(DisksOf(row), out Rest? ofItsDisks) && now - ofItsDisks.Since < rest)
            {
                return ofItsDisks.Why;
            }

            return putBackAt.TryGetValue(row.RecordingId, out Rest? itsOwn) && now - itsOwn.Since < rest ? itsOwn.Why : null;
        }
    }

    public void TurnedAway(RecordingMove row, MoveHold why, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(row);

        lock (gate)
        {
            turnedAwayAt[DisksOf(row)] = new Rest(why, at);
            lastTurnedAway[row.RecordingId] = at;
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

    public DateTimeOffset? LastTurnedAway(RecordingMove row)
    {
        ArgumentNullException.ThrowIfNull(row);

        lock (gate)
        {
            return lastTurnedAway.TryGetValue(row.RecordingId, out DateTimeOffset at) ? at : null;
        }
    }

    public void KeepOnly(IReadOnlyCollection<RecordingMove> underWay)
    {
        ArgumentNullException.ThrowIfNull(underWay);

        HashSet<RecordingId> moving = [.. underWay.Select(row => row.RecordingId)];
        HashSet<(OutputRoot From, OutputRoot To)> disks = [.. underWay.Select(DisksOf)];

        lock (gate)
        {
            RecordingId[] known =
            [
                .. asked.Keys,
                .. putBackAt.Keys,
                .. lastTurnedAway.Keys,
                .. oldFileStays,
                .. withoutEitherDisk.Keys,
            ];

            foreach (RecordingId gone in known.Where(recording => !moving.Contains(recording)))
            {
                asked.Remove(gone);
                putBackAt.Remove(gone);
                lastTurnedAway.Remove(gone);
                oldFileStays.Remove(gone);
                withoutEitherDisk.Remove(gone);
            }

            foreach ((OutputRoot From, OutputRoot To) gone in turnedAwayAt.Keys.Where(pair => !disks.Contains(pair)).ToArray())
            {
                turnedAwayAt.Remove(gone);
            }
        }
    }

    private static (OutputRoot From, OutputRoot To) DisksOf(RecordingMove row) => (row.From, row.To);

    private sealed record Rest(MoveHold Why, DateTimeOffset Since);
}
