using Carina.Domain.Recordings;

namespace Carina.TestSupport;

public sealed class HeldRecordingMoves : IRecordingMoveRepository
{
    private readonly Lock gate = new();

    private readonly Dictionary<RecordingId, RecordingMove> held = [];

    private readonly Dictionary<RecordingId, MoveCandidate> recordings = [];

    public int Turns { get; private set; }

    public List<int> EachAsked { get; } = [];

    public Func<RecordingMove, RecordingMove, bool>? BeforeStep { get; set; }

    public IReadOnlyList<RecordingMove> Rows
    {
        get
        {
            lock (gate)
            {
                return InOrder();
            }
        }
    }

    public void Hold(params RecordingMove[] moves)
    {
        lock (gate)
        {
            foreach (RecordingMove move in moves)
            {
                held[move.RecordingId] = move;
            }
        }
    }

    public void Keep(params MoveCandidate[] kept)
    {
        lock (gate)
        {
            foreach (MoveCandidate recording in kept)
            {
                recordings[recording.Id] = recording;
            }
        }
    }

    public void Discard(RecordingId recording)
    {
        lock (gate)
        {
            recordings.Remove(recording);
            held.Remove(recording);
        }
    }

    public Task TakeTurnAsync(CancellationToken cancellationToken)
    {
        lock (gate)
        {
            Turns++;
        }

        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<RecordingMove>> ListAsync(CancellationToken cancellationToken)
    {
        lock (gate)
        {
            return Task.FromResult(InOrder());
        }
    }

    public Task<RecordingMove?> FindAsync(RecordingId recording, CancellationToken cancellationToken)
    {
        lock (gate)
        {
            return Task.FromResult(held.GetValueOrDefault(recording));
        }
    }

    public Task<IReadOnlyDictionary<RecordingId, RecordingMove>> FindEachAsync(
        IReadOnlyCollection<RecordingId> asked,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(asked);

        lock (gate)
        {
            EachAsked.Add(asked.Count);

            return Task.FromResult<IReadOnlyDictionary<RecordingId, RecordingMove>>(
                held.Values.Where(move => asked.Contains(move.RecordingId)).ToDictionary(move => move.RecordingId));
        }
    }

    public Task<int> AskAsync(IReadOnlyList<RecordingMove> asked, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(asked);

        lock (gate)
        {
            int written = 0;

            foreach (RecordingMove move in asked.Where(MayBeWritten))
            {
                held[move.RecordingId] = move;
                written++;
            }

            return Task.FromResult(written);
        }
    }

    public Task<bool> StepAsync(RecordingMove before, RecordingMove after, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);

        if (BeforeStep?.Invoke(before, after) is false)
        {
            return Task.FromResult(false);
        }

        lock (gate)
        {
            if (!IsStillAsRead(before))
            {
                return Task.FromResult(false);
            }

            held[before.RecordingId] = after;

            return Task.FromResult(true);
        }
    }

    public Task<bool> RemoveAsync(RecordingMove before, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(before);

        lock (gate)
        {
            return Task.FromResult(IsStillAsRead(before) && held.Remove(before.RecordingId));
        }
    }

    public Task<bool> WithdrawAsync(RecordingId recording, CancellationToken cancellationToken)
    {
        lock (gate)
        {
            return Task.FromResult(
                held.TryGetValue(recording, out RecordingMove? move)
                && move.Step is RecordingMoveStep.Waiting
                && held.Remove(recording));
        }
    }

    public Task<int> ForgetAsync(OutputRoot from, RecordingMoveStep ended, CancellationToken cancellationToken)
        => Forgotten(move => move.From.Equals(from) && move.Step == ended);

    public Task<int> ForgetAsync(
        IReadOnlyCollection<RecordingId> recordings,
        RecordingMoveStep ended,
        CancellationToken cancellationToken)
        => Forgotten(move => recordings.Contains(move.RecordingId) && move.Step == ended);

    private Task<int> Forgotten(Func<RecordingMove, bool> isForgotten)
    {
        lock (gate)
        {
            List<RecordingId> gone = [.. held.Values.Where(isForgotten).Select(move => move.RecordingId)];

            gone.ForEach(recording => held.Remove(recording));

            return Task.FromResult(gone.Count);
        }
    }

    public Task<IReadOnlyList<MoveCandidate>> OnDiskAsync(OutputRoot disk, CancellationToken cancellationToken)
    {
        lock (gate)
        {
            return Task.FromResult<IReadOnlyList<MoveCandidate>>(
                [.. recordings.Values.Where(recording => recording.Disk.Equals(disk)).OrderBy(recording => recording.Id.Value)]);
        }
    }

    public Task<IReadOnlyList<MoveCandidate>> CandidatesAsync(
        IReadOnlyList<RecordingId> asked,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(asked);

        lock (gate)
        {
            return Task.FromResult<IReadOnlyList<MoveCandidate>>(
                [.. recordings.Values.Where(recording => asked.Contains(recording.Id)).OrderBy(recording => recording.Id.Value)]);
        }
    }

    private bool MayBeWritten(RecordingMove move)
        => recordings.TryGetValue(move.RecordingId, out MoveCandidate? recording)
           && recording.Disk.Equals(move.From)
           && (!held.TryGetValue(move.RecordingId, out RecordingMove? standing) || !standing.IsUnderWay);

    private bool IsStillAsRead(RecordingMove before)
        => held.TryGetValue(before.RecordingId, out RecordingMove? standing)
           && standing.Step == before.Step
           && string.Equals(standing.Reason, before.Reason, StringComparison.Ordinal);

    private IReadOnlyList<RecordingMove> InOrder()
        => [.. held.Values.OrderBy(move => move.AskedAt).ThenBy(move => move.RecordingId.Value)];
}
