using Carina.Domain.Segments;

namespace Carina.TestSupport;

public sealed class HeldSegmentLearningRounds : ISegmentLearningRoundRepository
{
    private readonly Lock gate = new();

    private readonly Dictionary<DateOnly, SegmentLearningRound> taken = [];

    private bool held;

    public bool HeldElsewhere { get; set; }

    public int Holds { get; private set; }

    public IReadOnlyList<SegmentLearningRound> Taken
    {
        get
        {
            lock (gate)
            {
                return [.. taken.Values.OrderBy(round => round.Day)];
            }
        }
    }

    public Task<bool> TakenAsync(DateOnly day, CancellationToken cancellationToken)
    {
        lock (gate)
        {
            return Task.FromResult(taken.ContainsKey(day));
        }
    }

    public Task<bool> TakeAsync(SegmentLearningRound round, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(round);

        lock (gate)
        {
            return Task.FromResult(taken.TryAdd(round.Day, round));
        }
    }

    public Task<DateTime?> LastReadAsync(CancellationToken cancellationToken)
        => Task.FromResult(Taken.Where(round => SegmentLearningRound.IsRead(round.Outcome)).Max(round => (DateTime?)round.TakenAt));

    public Task<LearningFigures?> LatestFiguresAsync(CancellationToken cancellationToken)
        => Task.FromResult(Taken.LastOrDefault(round => round.Figures is not null)?.Figures);

    public Task<IAsyncDisposable?> HoldAsync(CancellationToken cancellationToken)
    {
        lock (gate)
        {
            if (HeldElsewhere || held)
            {
                return Task.FromResult<IAsyncDisposable?>(null);
            }

            held = true;
            Holds++;

            return Task.FromResult<IAsyncDisposable?>(new Turn(this));
        }
    }

    private sealed class Turn(HeldSegmentLearningRounds rounds) : IAsyncDisposable
    {
        public ValueTask DisposeAsync()
        {
            lock (rounds.gate)
            {
                rounds.held = false;
            }

            return ValueTask.CompletedTask;
        }
    }
}
