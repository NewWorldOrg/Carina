namespace Carina.Domain.Recordings;

public sealed record MoveWish
{
    public const int MostAtOnce = 1000;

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
                $"Between one and {MostAtOnce} recordings are named at one asking.");
        }

        return new MoveWish(null, asked);
    }

    public IReadOnlyList<RecordingMove> Among(IReadOnlyList<RecordingMove> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);

        HashSet<RecordingId> named = [.. Recordings];

        return [.. rows.Where(row => From is { } from ? row.From.Equals(from) : named.Contains(row.RecordingId))];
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
    private static readonly Int128 MoreThanAnyDiskHolds = (Int128)long.MaxValue + 1;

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

        return Capped(Weight(moved));
    }

    public static IReadOnlyList<RecordingId> Unweighed(IReadOnlyList<RecordingMove> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);

        return [.. rows.Where(row => IsOnItsWay(row) && row.Bytes is null).Select(row => row.RecordingId)];
    }

    public static long Short(
        MoveTarget target,
        IReadOnlyList<MoveCandidate> fresh,
        IReadOnlyList<RecordingMove> rows,
        IReadOnlyList<MoveCandidate> weighedSince)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(fresh);
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(weighedSince);

        Dictionary<RecordingId, MoveCandidate> since = weighedSince.ToDictionary(candidate => candidate.Id);
        Int128 needed = Weight(fresh) + target.StillToBeWritten;

        foreach (RecordingMove row in rows.Where(row => row.To.Equals(target.Disk) && IsOnItsWay(row)))
        {
            needed += row.Bytes ?? Weight(since.GetValueOrDefault(row.RecordingId));
        }

        return needed > target.FreeBytes ? Capped(needed - target.FreeBytes) : 0;
    }

    private static bool IsOnItsWay(RecordingMove row) => row.Step is RecordingMoveStep.Waiting or RecordingMoveStep.Copying;

    private static Int128 Weight(IReadOnlyList<MoveCandidate> moved)
    {
        Int128 bytes = Int128.Zero;

        foreach (MoveCandidate candidate in moved)
        {
            bytes += Weight(candidate);
        }

        return bytes;
    }

    private static Int128 Weight(MoveCandidate? candidate) => candidate switch
    {
        null => MoreThanAnyDiskHolds,
        { InFlight: false, Bytes: { } observed } => observed,
        _ => RecordingDemand
            .AtTheHeaviestRate(candidate.WindowStart, candidate.WindowEnd)
            .HeaviestBytes(candidate.WindowStart),
    };

    private static long Capped(Int128 bytes) => bytes > long.MaxValue ? long.MaxValue : (long)bytes;
}
