namespace Carina.Domain.Recordings;

public sealed class RecordingReads
{
    private readonly Lock gate = new();

    private readonly Dictionary<RecordingId, int> open = [];

    private readonly Dictionary<RecordingId, Relocation> moved = [];

    public RecordingRead Begin(RecordingId recording, OutputRoot asRead)
    {
        ArgumentNullException.ThrowIfNull(recording);
        ArgumentNullException.ThrowIfNull(asRead);

        lock (gate)
        {
            open[recording] = open.GetValueOrDefault(recording) + 1;

            return new RecordingRead(this, recording, WhereItIs(recording, asRead));
        }
    }

    public OutputRoot Now(RecordingId recording, OutputRoot asRead)
    {
        ArgumentNullException.ThrowIfNull(recording);
        ArgumentNullException.ThrowIfNull(asRead);

        lock (gate)
        {
            return WhereItIs(recording, asRead);
        }
    }

    public bool IsBeingRead(RecordingId recording)
    {
        ArgumentNullException.ThrowIfNull(recording);

        lock (gate)
        {
            return open.ContainsKey(recording);
        }
    }

    public void Moved(RecordingId recording, OutputRoot from, OutputRoot to)
    {
        ArgumentNullException.ThrowIfNull(recording);
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(to);

        lock (gate)
        {
            moved[recording] = new Relocation(from, to);
        }
    }

    internal void End(RecordingId recording)
    {
        lock (gate)
        {
            int left = open.GetValueOrDefault(recording) - 1;

            if (left > 0)
            {
                open[recording] = left;

                return;
            }

            open.Remove(recording);
        }
    }

    private OutputRoot WhereItIs(RecordingId recording, OutputRoot asRead)
        => moved.TryGetValue(recording, out Relocation? relocation) && relocation.From.Equals(asRead)
            ? relocation.To
            : asRead;

    private sealed record Relocation(OutputRoot From, OutputRoot To);
}

public sealed class RecordingRead : IDisposable
{
    private readonly RecordingReads reads;

    private readonly RecordingId recording;

    private int ended;

    internal RecordingRead(RecordingReads reads, RecordingId recording, OutputRoot root)
    {
        this.reads = reads;
        this.recording = recording;
        Root = root;
    }

    public OutputRoot Root { get; }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref ended, 1) is 0)
        {
            reads.End(recording);
        }
    }
}
