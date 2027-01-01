using Carina.Domain.Reservations;

using Puppis.Contracts;

namespace Carina.Domain.Recordings;

public enum MoveHold
{
    AnotherMove = 1,

    LedgerCheck = 2,

    ComingStart = 3,

    Use = 4,

    Recording = 5,

    Disk = 6,
}

public sealed record MoveSurroundings(bool StartIsNear, IReadOnlySet<OutputRoot> WrittenTo)
{
    public static readonly MoveSurroundings Clear = new(false, new HashSet<OutputRoot>());

    public IReadOnlySet<RecordingId> NotYetConcluded { get; init; } = new HashSet<RecordingId>();

    public bool CheckIsRunning { get; init; }

    public bool ACopyIsUnderWay { get; init; }

    public IReadOnlySet<OutputRoot> Away { get; init; } = new HashSet<OutputRoot>();

    public IReadOnlySet<OutputRoot> Unlisted { get; init; } = new HashSet<OutputRoot>();

    public IReadOnlySet<OutputRoot> OutOfSight { get; init; } = new HashSet<OutputRoot>();

    public static MoveSurroundings Of(
        IReadOnlyList<Recording> inFlight,
        IEnumerable<RecordingTick> due,
        DateTime now,
        TimeSpan clearOfAStart)
    {
        ArgumentNullException.ThrowIfNull(inFlight);
        ArgumentNullException.ThrowIfNull(due);

        return new MoveSurroundings(
            due.Any(tick => !tick.InFlight && tick.EffectiveStartAt <= now + clearOfAStart),
            inFlight.Where(recording => recording.MayStillBeWritten(now)).Select(recording => recording.OutputRoot).ToHashSet())
        {
            NotYetConcluded = inFlight.Select(recording => recording.Id).ToHashSet(),
        };
    }

    public static bool IsThere(IReadOnlyList<StorageRootDto> measured, OutputRoot disk)
    {
        ArgumentNullException.ThrowIfNull(measured);
        ArgumentNullException.ThrowIfNull(disk);

        return StorageRoots.Find(measured, disk.Value) is { TotalBytes: > 0 };
    }

    public static bool IsListed(IReadOnlyList<StorageRootDto> measured, OutputRoot disk)
    {
        ArgumentNullException.ThrowIfNull(measured);
        ArgumentNullException.ThrowIfNull(disk);

        return StorageRoots.Find(measured, disk.Value) is not null;
    }

    public static IReadOnlySet<OutputRoot> DisksOf(IEnumerable<RecordingMove> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);

        return rows.SelectMany(row => (OutputRoot[])[row.From, row.To]).ToHashSet();
    }

    public MoveHold? HoldOn(RecordingMove row, bool isUsed)
    {
        ArgumentNullException.ThrowIfNull(row);

        bool copying = row.Step is RecordingMoveStep.Copying;
        bool waiting = row.Step is RecordingMoveStep.Waiting;
        bool used = isUsed && !copying;
        bool notConcluded = waiting && NotYetConcluded.Contains(row.RecordingId);
        bool away = Touches(copying ? Unlisted : Away, row);
        bool targetUnseen = waiting && OutOfSight.Contains(row.To);
        bool readingUnseen = (used || notConcluded) && OutOfSight.Contains(WhereItIsRead(row));

        if (away || targetUnseen || readingUnseen)
        {
            return MoveHold.Disk;
        }

        if ((copying || waiting) && (Touches(WrittenTo, row) || notConcluded))
        {
            return MoveHold.Recording;
        }

        if (used)
        {
            return MoveHold.Use;
        }

        if ((copying || waiting) && StartIsNear)
        {
            return MoveHold.ComingStart;
        }

        if (!copying && CheckIsRunning)
        {
            return MoveHold.LedgerCheck;
        }

        return waiting && ACopyIsUnderWay ? MoveHold.AnotherMove : null;
    }

    private static OutputRoot WhereItIsRead(RecordingMove row)
        => row.Step is RecordingMoveStep.Switched ? row.To : row.From;

    private static bool Touches(IReadOnlySet<OutputRoot> disks, RecordingMove row)
        => disks.Contains(row.From) || disks.Contains(row.To);
}
