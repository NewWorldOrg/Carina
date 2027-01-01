using Puppis.Contracts;

namespace Carina.Domain.Recordings;

public enum DiskPassedOver
{
    NotFound = 1,

    Unmeasured = 2,

    NotWritable = 3,

    ShortOfRoom = 4,

    StartUnanswered = 5,
}

public sealed record DiskSetAside(OutputRoot Root, DiskPassedOver Because);

public sealed record DiskReadings(
    IReadOnlyList<StorageRootDto>? Answered,
    IReadOnlyList<StorageRootDto> LastMeasured,
    IReadOnlySet<string> FoldersOutOfSight);

public sealed record PlacedDisk(OutputRoot Root, DiskPrecheckVerdict Verdict);

public sealed record RecordingPlacement
{
    private const int HoldsTheProgramme = 0;

    private const int HoldsTheProgrammeOutOfSight = 1;

    private const int ShortOfRoom = 2;

    private const int ShortOfRoomOutOfSight = 3;

    private const int MeasuredBefore = 4;

    private const int MeasuredBeforeOutOfSight = 5;

    private const int NeverMeasured = 6;

    private RecordingPlacement(IReadOnlyList<PlacedDisk> inOrder, OutputRoot? pinned, DiskPassedOver? fixedPassedOver)
    {
        InOrder = inOrder;
        Fixed = pinned;
        FixedPassedOver = fixedPassedOver;
    }

    public IReadOnlyList<PlacedDisk> InOrder { get; }

    public OutputRoot? Fixed { get; }

    public DiskPassedOver? FixedPassedOver { get; }

    public bool EveryDiskIsMeasuredAndShort
        => InOrder.Count > 0
            && InOrder.All(placed => placed.Verdict.Shortfall
                is DiskShortfall.NoRoomLeft or DiskShortfall.ShortOfTheEstimate);

    public static RecordingPlacement Of(
        DisksInUse disks,
        DiskReadings readings,
        IReadOnlyList<RootDemand> running,
        RecordingDemand starting,
        DateTime asOf,
        IReadOnlyList<DiskSetAside> setAside)
    {
        ArgumentNullException.ThrowIfNull(disks);
        ArgumentNullException.ThrowIfNull(readings);
        ArgumentNullException.ThrowIfNull(running);
        ArgumentNullException.ThrowIfNull(starting);
        ArgumentNullException.ThrowIfNull(setAside);

        List<Weighed> byRoom =
        [
            .. disks.Roots
                .Select(root => Weigh(root, disks, readings, running, starting, asOf))
                .OrderBy(weighed => weighed.Standing)
                .ThenByDescending(weighed => weighed.RoomLeft)
                .ThenBy(weighed => weighed.InFlight)
                .ThenBy(weighed => weighed.AfterTheConfigured)
                .ThenBy(weighed => weighed.Root.Value, StringComparer.Ordinal),
        ];

        Weighed? pinned = disks.Fixed is { } named ? byRoom.FirstOrDefault(weighed => weighed.Root.Equals(named)) : null;

        if (pinned is { Standing: HoldsTheProgramme })
        {
            byRoom.Remove(pinned);
            byRoom.Insert(0, pinned);
        }

        List<Weighed> inOrder =
        [
            .. byRoom.Where(weighed => Aside(setAside, weighed.Root) is null),
            .. byRoom.Where(weighed => Aside(setAside, weighed.Root) is not null),
        ];

        return new RecordingPlacement(
            [.. inOrder.Select(weighed => new PlacedDisk(weighed.Root, weighed.Verdict))],
            pinned?.Root,
            pinned is null || ReferenceEquals(inOrder[0], pinned)
                ? null
                : Aside(setAside, pinned.Root)?.Because ?? WhyNot(pinned, readings));
    }

    public static OutcomeDetail KeptOffTheFixedDisk(DiskPassedOver because, DateTime at)
        => new(RecordingFaults.OfTheFixedDiskPassedOver(because), null, string.Empty, at);

    public DiskPassedOver? WhyNotOnTheFixedDisk(OutputRoot startedOn, DiskPassedOver? refusedJustNow)
    {
        ArgumentNullException.ThrowIfNull(startedOn);

        if (Fixed is null || Fixed.Equals(startedOn))
        {
            return null;
        }

        return refusedJustNow
            ?? FixedPassedOver
            ?? throw new InvalidOperationException(
                "A recording starts on another disk than the fixed one only after the fixed one was passed over or "
                + "refused, so one of the two says why.");
    }

    private static Weighed Weigh(
        OutputRoot root,
        DisksInUse disks,
        DiskReadings readings,
        IReadOnlyList<RootDemand> running,
        RecordingDemand starting,
        DateTime asOf)
    {
        IReadOnlyList<RecordingDemand> onIt = [.. running.Where(demand => demand.Root.Equals(root)).Select(demand => demand.Demand)];
        Int128 committed = onIt.Aggregate(Int128.Zero, (sum, demand) => sum + demand.HeaviestBytes(asOf));
        StorageRootDto? declared = StorageRoots.Find(readings.Answered, root.Value);
        DiskPrecheckVerdict verdict = DiskPrecheck.Weigh(root, readings.Answered, starting, onIt, asOf);
        int afterTheConfigured = readings.Answered is null && root.Equals(disks.Configured) ? 0 : 1;

        if (declared is { TotalBytes: > 0, Writable: true })
        {
            Int128 left = declared.FreeBytes - committed;
            int standing = Standing(left >= starting.HeaviestBytes(asOf), IsOutOfSight(declared, readings));

            return new Weighed(root, standing, left, onIt.Count, 1, verdict, declared);
        }

        if (StorageRoots.Find(readings.LastMeasured, root.Value) is not { TotalBytes: > 0 } before)
        {
            return new Weighed(root, NeverMeasured, Int128.Zero, 0, afterTheConfigured, verdict, declared);
        }

        int measuredBefore = IsOutOfSight(before, readings) ? MeasuredBeforeOutOfSight : MeasuredBefore;

        return new Weighed(root, measuredBefore, before.FreeBytes - committed, onIt.Count, 1, verdict, declared);
    }

    private static int Standing(bool holdsTheProgramme, bool outOfSight)
        => (holdsTheProgramme, outOfSight) switch
        {
            (true, false) => HoldsTheProgramme,
            (true, true) => HoldsTheProgrammeOutOfSight,
            (false, false) => ShortOfRoom,
            (false, true) => ShortOfRoomOutOfSight,
        };

    private static bool IsOutOfSight(StorageRootDto measured, DiskReadings readings)
        => measured.Folder is { } folder && readings.FoldersOutOfSight.Contains(folder);

    private static DiskSetAside? Aside(IReadOnlyList<DiskSetAside> setAside, OutputRoot root)
        => setAside.FirstOrDefault(aside => aside.Root.Equals(root));

    private static DiskPassedOver WhyNot(Weighed pinned, DiskReadings readings)
    {
        if (readings.Answered is null)
        {
            return DiskPassedOver.Unmeasured;
        }

        if (pinned.Declared is not { } declared)
        {
            return DiskPassedOver.NotFound;
        }

        if (declared.TotalBytes <= 0)
        {
            return DiskPassedOver.Unmeasured;
        }

        if (!declared.Writable)
        {
            return DiskPassedOver.NotWritable;
        }

        return IsOutOfSight(declared, readings) ? DiskPassedOver.NotFound : DiskPassedOver.ShortOfRoom;
    }

    private sealed record Weighed(
        OutputRoot Root,
        int Standing,
        Int128 RoomLeft,
        int InFlight,
        int AfterTheConfigured,
        DiskPrecheckVerdict Verdict,
        StorageRootDto? Declared);
}
