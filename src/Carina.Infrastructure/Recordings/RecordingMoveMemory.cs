using Carina.Domain.Recordings;

namespace Carina.Infrastructure.Recordings;

public sealed class RecordingMoveMemory
{
    private readonly Lock gate = new();

    private readonly Dictionary<RecordingId, RecordingMove> asked = [];

    private readonly Dictionary<RecordingId, DateTimeOffset> putBackAt = [];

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

    public void KeepOnly(IReadOnlySet<RecordingId> underWay)
    {
        ArgumentNullException.ThrowIfNull(underWay);

        lock (gate)
        {
            foreach (RecordingId gone in asked.Keys.Concat(putBackAt.Keys).Where(known => !underWay.Contains(known)).ToArray())
            {
                asked.Remove(gone);
                putBackAt.Remove(gone);
            }
        }
    }
}
