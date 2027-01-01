namespace Carina.Domain.Recordings;

public sealed record MoveWish
{
    public const int MostAtOnce = 100;

    private MoveWish(OutputRoot? from, IReadOnlyList<RecordingId> recordings)
    {
        From = from;
        Recordings = recordings;
    }

    public OutputRoot? From { get; }

    public IReadOnlyList<RecordingId> Recordings { get; }

    public static MoveWish EverythingOn(OutputRoot from)
    {
        ArgumentNullException.ThrowIfNull(from);

        return new MoveWish(from, []);
    }

    public static MoveWish These(IReadOnlyList<RecordingId> recordings)
    {
        ArgumentNullException.ThrowIfNull(recordings);

        RecordingId[] asked = [.. recordings.Distinct()];

        if (asked.Length is 0 or > MostAtOnce)
        {
            throw new ArgumentOutOfRangeException(
                nameof(recordings),
                asked.Length,
                $"Between one and {MostAtOnce} recordings are moved at one asking.");
        }

        return new MoveWish(null, asked);
    }
}

public sealed record MoveTarget(OutputRoot Disk, long FreeBytes, Int128 StillToBeWritten);

public enum MoveRefusal
{
    NoSuchRecording = 1,

    CannotBeUsed = 2,

    NoRoom = 3,

    AnotherTarget = 4,

    BeingThrownAway = 5,
}

public sealed record MovePlanLine(OutputRoot Disk, long FreeBytes, int Count, long Bytes, long ShortBytes);

public sealed record MovePlan(int Asked, IReadOnlyList<MovePlanLine> Targets);

public sealed record MoveAsked(MoveRefusal? Refusal, OutputRoot To, int Total, int AlreadyThere)
{
    public static MoveAsked Refused(MoveRefusal refusal, OutputRoot to) => new(refusal, to, 0, 0);
}

public static class MoveWeighing
{
    public static IReadOnlyList<MoveCandidate> LeavingFor(IReadOnlyList<MoveCandidate> asked, OutputRoot to)
    {
        ArgumentNullException.ThrowIfNull(asked);
        ArgumentNullException.ThrowIfNull(to);

        return [.. asked.Where(candidate => !candidate.Disk.Equals(to))];
    }

    public static IReadOnlyList<MoveCandidate> NotYetAsked(IReadOnlyList<MoveCandidate> leaving, IReadOnlyList<RecordingMove> rows)
    {
        ArgumentNullException.ThrowIfNull(leaving);
        ArgumentNullException.ThrowIfNull(rows);

        HashSet<RecordingId> underWay = [.. rows.Where(row => row.IsUnderWay).Select(row => row.RecordingId)];

        return [.. leaving.Where(candidate => !underWay.Contains(candidate.Id))];
    }

    public static bool LeavesADiskBoundElsewhere(
        IReadOnlyList<MoveCandidate> leaving,
        IReadOnlyList<RecordingMove> rows,
        OutputRoot to)
    {
        ArgumentNullException.ThrowIfNull(leaving);
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(to);

        HashSet<OutputRoot> boundElsewhere = [.. rows.Where(row => row.IsUnderWay && !row.To.Equals(to)).Select(row => row.From)];

        return leaving.Any(candidate => boundElsewhere.Contains(candidate.Disk));
    }

    public static long Bytes(IReadOnlyList<MoveCandidate> moved)
    {
        ArgumentNullException.ThrowIfNull(moved);

        Int128 bytes = Int128.Zero;

        foreach (MoveCandidate candidate in moved)
        {
            bytes += candidate.InFlight
                ? RecordingDemand.AtTheHeaviestRate(candidate.WindowStart, candidate.WindowEnd).HeaviestBytes(candidate.WindowStart)
                : candidate.Bytes ?? 0;
        }

        return Capped(bytes);
    }

    public static long Short(MoveTarget target, long bytes, IReadOnlyList<RecordingMove> rows)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(rows);

        Int128 onItsWay = Int128.Zero;

        foreach (RecordingMove row in rows.Where(row => row.To.Equals(target.Disk) && row.Step is RecordingMoveStep.Waiting or RecordingMoveStep.Copying))
        {
            onItsWay += row.Bytes ?? 0;
        }

        Int128 needed = bytes + onItsWay + target.StillToBeWritten;

        return needed > target.FreeBytes ? Capped(needed - target.FreeBytes) : 0;
    }

    private static long Capped(Int128 bytes) => bytes > long.MaxValue ? long.MaxValue : (long)bytes;
}
