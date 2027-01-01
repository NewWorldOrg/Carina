using Carina.Domain.Driver;
using Carina.Domain.DriverStatus;
using Carina.Domain.Encodings;
using Carina.Domain.Integrity;
using Carina.Domain.Recordings;
using Carina.Domain.Reservations;

using Puppis.Contracts;

namespace Carina.Infrastructure.Recordings;

public enum DiskBoardStanding
{
    Read = 1,

    DriverRefused = 2,

    DriverUnreachable = 3,
}

public sealed record DiskBoard(
    bool CanFind,
    OutputRoot? Fixed,
    OutputRoot? Next,
    IReadOnlyList<DiskLine> Disks,
    DiskSights Sights);

public sealed record DiskBoardRead(DiskBoardStanding Standing, DiskBoard? Board, string? Said);

public sealed class RecordingDiskBoard(
    StorageMonitor storage,
    IDriverClient driver,
    IDriverStatusReader status,
    IRecordingDiskRepository disks,
    IRecordingMoveRepository moves,
    IRecordingRepository recordings,
    IReservationRecordingContract reservations,
    IRecordingEncodes encodes,
    IOutputRootMounts mounts,
    IIntegrityCheckWatch checks,
    RecordingMoveMemory memory,
    IDiskFolderSight sight,
    IntegritySettings mounted,
    ReservedDiskNames reserved,
    RecordingSettings settings,
    RecordingMoveSettings moving,
    TimeProvider clock)
{
    public static readonly TimeSpan NextStartWithin = TimeSpan.FromDays(8);

    public async Task<bool> CanFindAsync(CancellationToken cancellationToken)
    {
        DriverObservation observed = await status.ReadAsync(cancellationToken);

        return observed.Hello is not { } hello || hello.Supports(DriverCapabilities.RecordingDisks);
    }

    public async Task<DiskBoardRead> ReadAsync(CancellationToken cancellationToken)
    {
        bool canFind = await CanFindAsync(cancellationToken);
        DriverCall<IReadOnlyList<StorageRootDto>> declared =
            await storage.ReadNoOlderThanAsync(DiskPrecheckService.FreshForAStart, cancellationToken);

        if (!declared.TryGetValue(out IReadOnlyList<StorageRootDto>? measured))
        {
            return Unread(declared);
        }

        if (!canFind)
        {
            return new DiskBoardRead(DiskBoardStanding.Read, await ComposeAsync(false, measured, [], cancellationToken), null);
        }

        DriverCall<IReadOnlyList<StorageDiskDto>> looked = await driver.GetDisksAsync(cancellationToken);

        return looked.TryGetValue(out IReadOnlyList<StorageDiskDto>? found)
            ? new DiskBoardRead(DiskBoardStanding.Read, await ComposeAsync(true, measured, found, cancellationToken), null)
            : Unread(looked);
    }

    public async Task<DiskLine> LineAsync(OutputRoot name, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(name);

        DiskBoard board = (await ReadAsync(cancellationToken)).Board
            ?? await ComposeAsync(true, [], [], cancellationToken);

        return DiskListing.LineOf(name, board.Sights);
    }

    public async Task<bool> KnowsAsync(OutputRoot name, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(name);

        return (await ConfiguredAsync(cancellationToken)).Holds(name)
            || (await disks.ListAsync(cancellationToken)).Any(row => row.Name.Equals(name));
    }

    public async Task<ConfiguredRoots> ConfiguredAsync(CancellationToken cancellationToken)
    {
        DriverCall<IReadOnlyList<StorageRootDto>> declared =
            await storage.ReadNoOlderThanAsync(DiskPrecheckService.FreshForAStart, cancellationToken);

        return Configured(declared.TryGetValue(out IReadOnlyList<StorageRootDto>? measured) ? measured : []);
    }

    private async Task<DiskBoard> ComposeAsync(
        bool canFind,
        IReadOnlyList<StorageRootDto> measured,
        IReadOnlyList<StorageDiskDto> found,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<RecordingDisk> rows = canFind ? await disks.ListAsync(cancellationToken) : [];
        DateTime now = clock.GetUtcNow().UtcDateTime;
        IReadOnlyList<Recording> written = await recordings.ListInFlightAsync(cancellationToken);
        RecordingTick[] ahead =
        [
            .. (await reservations.DueAtAsync(now, NextStartWithin, cancellationToken)).Where(tick => !tick.InFlight),
        ];
        IReadOnlySet<string> seen = await SeenAsync(found, cancellationToken);
        IReadOnlyList<RecordingMove> asked = canFind ? await moves.ListAsync(cancellationToken) : [];
        RecordingMove[] underWay = [.. asked.Where(row => row.IsUnderWay)];
        DiskSights sights = new(
            rows,
            Configured(measured),
            measured,
            found,
            seen,
            await disks.TallyAsync(cancellationToken),
            asked,
            MoveSurroundings.Of(written, ahead, now, moving.ClearOfAStart) with
            {
                CheckIsRunning = checks.IsRunning,
                ACopyIsUnderWay = underWay.Any(row => row.Step is RecordingMoveStep.Copying),
                Away = Touched(underWay).Where(disk => !MoveSurroundings.IsThere(measured, disk)).ToHashSet(),
                Unlisted = Touched(underWay).Where(disk => !MoveSurroundings.IsListed(measured, disk)).ToHashSet(),
                OutOfSight = Touched(underWay).Where(disk => !IsSeen(disk, found, seen)).ToHashSet(),
            },
            reserved)
        {
            Used = await UsedAsync(underWay, cancellationToken),
            Resting = Resting(underWay),
        };
        DisksInUse inUse = canFind
            ? DisksInUse.Of(rows, settings.OutputRoot)
            : DisksInUse.OnlyTheConfigured(settings.OutputRoot);
        RecordingPlacement placed = RecordingPlacement.Of(
            inUse,
            new DiskReadings(measured, storage.LastMeasured, OutOfSight(found, seen)),
            [.. written.Select(OnItsDisk)],
            Starting(ahead, now),
            now,
            []);

        return new DiskBoard(canFind, inUse.Fixed, placed.InOrder.FirstOrDefault()?.Root, DiskListing.Of(sights), sights);
    }

    private async Task<IReadOnlySet<RecordingId>> UsedAsync(
        IReadOnlyList<RecordingMove> underWay,
        CancellationToken cancellationToken)
    {
        RecordingId[] asked = [.. underWay.Select(row => row.RecordingId)];

        if (asked.Length is 0)
        {
            return new HashSet<RecordingId>();
        }

        HashSet<RecordingId> used = [.. await encodes.WhichAreUnderWayAsync(asked, cancellationToken)];
        used.UnionWith(asked.Where(mounts.Reads.IsBeingRead));

        return used;
    }

    private IReadOnlyDictionary<RecordingId, MoveHold> Resting(IReadOnlyList<RecordingMove> underWay)
    {
        DateTimeOffset now = clock.GetUtcNow();
        Dictionary<RecordingId, MoveHold> resting = [];

        foreach (RecordingMove row in underWay)
        {
            if (WhyItRests(row, now) is { } why)
            {
                resting[row.RecordingId] = why;
            }
        }

        return resting;
    }

    private MoveHold? WhyItRests(RecordingMove row, DateTimeOffset now)
        => row.Step switch
        {
            RecordingMoveStep.Waiting => memory.WhyItRests(row, now, moving.RestAfterBeingPutBack),
            RecordingMoveStep.Switched when memory.TheOldFileStays(row.RecordingId) => MoveHold.Disk,
            _ => null,
        };

    private static IEnumerable<OutputRoot> Touched(IReadOnlyList<RecordingMove> underWay)
        => underWay.SelectMany(row => (OutputRoot[])[row.From, row.To]).Distinct();

    private bool IsSeen(OutputRoot disk, IReadOnlyList<StorageDiskDto> found, IReadOnlySet<string> seen)
        => mounted.OutputRoots.Any(root => root.Root.Equals(disk))
            || found.Any(held => string.Equals(held.Name, disk.Value, StringComparison.Ordinal) && seen.Contains(held.Folder));

    private async Task<IReadOnlySet<string>> SeenAsync(IReadOnlyList<StorageDiskDto> found, CancellationToken cancellationToken)
    {
        StorageDiskDto[] asked = [.. found.Where(disk => DiskFolder.IsUsable(disk.Folder))];
        bool[] seen = await Task.WhenAll(asked.Select(disk => sight.SeesAsync(
            new DiskFolder(disk.Folder),
            disk.Name is not null,
            cancellationToken)));

        return asked.Where((_, index) => seen[index]).Select(disk => disk.Folder).ToHashSet(StringComparer.Ordinal);
    }

    private static IReadOnlySet<string> OutOfSight(IReadOnlyList<StorageDiskDto> found, IReadOnlySet<string> seen)
        => found.Select(disk => disk.Folder).Where(folder => !seen.Contains(folder)).ToHashSet(StringComparer.Ordinal);

    private ConfiguredRoots Configured(IReadOnlyList<StorageRootDto> measured)
        => new(
            settings.OutputRoot,
            [
                .. mounted.OutputRoots.Select(root => root.Root),
                .. measured
                    .Where(root => root.Folder is null && OutputRoot.IsUsable(root.Name))
                    .Select(root => new OutputRoot(root.Name)),
            ]);

    private static RecordingDemand Starting(IReadOnlyList<RecordingTick> ahead, DateTime now)
        => ahead.MinBy(tick => tick.EffectiveStartAt) is { } nearest && nearest.EffectiveStartAt < nearest.EffectiveEndAt
            ? RecordingDemand.AtTheHeaviestRate(nearest.EffectiveStartAt, nearest.EffectiveEndAt)
            : RecordingDemand.AtTheHeaviestRate(now - TimeSpan.FromTicks(1), now);

    private static RootDemand OnItsDisk(Recording recording)
        => new(
            recording.OutputRoot,
            RecordingDemand.AtTheHeaviestRate(recording.ExpectedWindowStart, recording.ExpectedWindowEnd));

    private static DiskBoardRead Unread<T>(DriverCall<T> call)
        => new(
            call.Outcome is DriverCallOutcome.Unreachable ? DiskBoardStanding.DriverUnreachable : DiskBoardStanding.DriverRefused,
            null,
            DriverCallSaid.Of(call));
}
