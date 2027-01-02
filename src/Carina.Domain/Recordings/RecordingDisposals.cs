namespace Carina.Domain.Recordings;

public sealed class RecordingDisposals : IRecordingDisposals
{
    private readonly Lock gate = new();

    private readonly HashSet<RecordingId> underWay = [];

    public bool IsUnderWay(RecordingId recording)
    {
        ArgumentNullException.ThrowIfNull(recording);

        lock (gate)
        {
            return underWay.Contains(recording);
        }
    }

    public IDisposable? Begin(RecordingId recording)
    {
        ArgumentNullException.ThrowIfNull(recording);

        lock (gate)
        {
            return underWay.Add(recording) ? new Held(this, recording) : null;
        }
    }

    private void End(RecordingId recording)
    {
        lock (gate)
        {
            underWay.Remove(recording);
        }
    }

    private sealed class Held(RecordingDisposals disposals, RecordingId recording) : IDisposable
    {
        private int ended;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref ended, 1) is 0)
            {
                disposals.End(recording);
            }
        }
    }
}
