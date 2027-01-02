using Carina.Domain.Recordings;

namespace Carina.Infrastructure.Recordings;

public readonly record struct RecordingWorked<TState>(TState? Settled, OutputRoot? DiskFoundAway)
    where TState : struct, Enum
{
    public static RecordingWorked<TState> LeftAsItWas => new(null, null);

    public static RecordingWorked<TState> Settling(TState settled) => new(settled, null);

    public static RecordingWorked<TState> FindingAway(OutputRoot disk) => new(null, disk);
}

public sealed class RecordingPassTally<TState>
    where TState : struct, Enum
{
    private readonly HashSet<RecordingId> taken = [];

    private readonly HashSet<OutputRoot> away = [];

    private readonly Dictionary<TState, int> settled = [];

    public int Read { get; private set; }

    public bool GaveWay { get; private set; }

    public int DisksAway => away.Count;

    public int TalliedAs(TState state) => settled.GetValueOrDefault(state);

    public IReadOnlyList<OutputRoot> StillWithinReach(IReadOnlyList<OutputRoot> roots)
        => [.. roots.Where(root => !away.Contains(root))];

    public bool IsStillToTake(RecordingId id, OutputRoot root) => !taken.Contains(id) && !away.Contains(root);

    public void Count(RecordingId id, RecordingWorked<TState> worked)
    {
        taken.Add(id);

        if (worked.DiskFoundAway is { } disk)
        {
            away.Add(disk);

            return;
        }

        Read++;

        if (worked.Settled is { } state)
        {
            settled[state] = TalliedAs(state) + 1;
        }
    }

    public void GiveWay(int leftForNextTime)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(leftForNextTime);

        GaveWay = true;
        Read += leftForNextTime;
    }
}
