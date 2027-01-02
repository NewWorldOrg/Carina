using Carina.Domain.Driver;
using Carina.Domain.DriverStatus;
using Carina.Domain.Recordings;
using Carina.Domain.Reservations;

using Puppis.Contracts;

namespace Carina.Infrastructure.Recordings;

public sealed class DiskPrecheckService(
    StorageMonitor storage,
    DiskFolderLooks folders,
    IDriverStatusReader status,
    RecordingSettings settings)
{
    public static readonly TimeSpan FreshForAStart = TimeSpan.FromSeconds(5);

    private static readonly IReadOnlySet<string> NoneLookedAt = new HashSet<string>(StringComparer.Ordinal);

    private readonly Lock gate = new();

    private readonly Dictionary<Guid, List<DiskSetAside>> refused = [];

    public async Task<RecordingPlacement> ForAStartAsync(
        ReservationId reservation,
        IReadOnlyList<RecordingDisk> rows,
        RecordingDemand starting,
        IReadOnlyList<RootDemand> running,
        DateTime asOf,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(reservation);

        DisksInUse inUse = await InUseAsync(rows, cancellationToken);
        Task<DriverCall<IReadOnlyList<StorageRootDto>>> measuring =
            storage.ReadNoOlderThanAsync(FreshForAStart, cancellationToken);
        Task<IReadOnlySet<string>> looking = folders.OutOfSightAsync(FoldersOf(inUse, rows), cancellationToken);

        await Task.WhenAll(measuring, looking);

        return RecordingPlacement.Of(
            inUse,
            Read(await measuring, await looking),
            running,
            starting,
            asOf,
            SetAsideFor(reservation));
    }

    public async Task<RecordingPlacement> ForARetryAsync(
        IReadOnlyList<RecordingDisk> rows,
        RecordingDemand starting,
        IReadOnlyList<RootDemand> running,
        DateTime asOf,
        CancellationToken cancellationToken)
        => RecordingPlacement.Of(
            await InUseAsync(rows, cancellationToken),
            Read(await storage.ReadAsync(cancellationToken), NoneLookedAt),
            running,
            starting,
            asOf,
            []);

    public void Refused(ReservationId reservation, OutputRoot disk, DiskPassedOver because)
    {
        ArgumentNullException.ThrowIfNull(reservation);
        ArgumentNullException.ThrowIfNull(disk);

        lock (gate)
        {
            if (!refused.TryGetValue(reservation.Value, out List<DiskSetAside>? aside))
            {
                aside = [];
                refused[reservation.Value] = aside;
            }

            aside.RemoveAll(held => held.Root.Equals(disk));
            aside.Add(new DiskSetAside(disk, because));
        }
    }

    public void Started(ReservationId reservation)
    {
        ArgumentNullException.ThrowIfNull(reservation);

        lock (gate)
        {
            refused.Remove(reservation.Value);
        }
    }

    public void KeepOnly(IReadOnlySet<Guid> due)
    {
        ArgumentNullException.ThrowIfNull(due);

        lock (gate)
        {
            foreach (Guid reservation in refused.Keys.Where(held => !due.Contains(held)).ToList())
            {
                refused.Remove(reservation);
            }
        }
    }

    private IReadOnlyList<DiskSetAside> SetAsideFor(ReservationId reservation)
    {
        lock (gate)
        {
            return refused.TryGetValue(reservation.Value, out List<DiskSetAside>? aside) ? [.. aside] : [];
        }
    }

    private static IReadOnlyList<DiskFolder> FoldersOf(DisksInUse inUse, IReadOnlyList<RecordingDisk> rows)
        => [.. rows.Where(row => inUse.Roots.Contains(row.Name)).Select(row => row.Folder).OfType<DiskFolder>()];

    private DiskReadings Read(DriverCall<IReadOnlyList<StorageRootDto>> answer, IReadOnlySet<string> foldersOutOfSight)
        => new(
            answer.TryGetValue(out IReadOnlyList<StorageRootDto>? roots) ? roots : null,
            storage.LastMeasured,
            foldersOutOfSight);

    private async Task<DisksInUse> InUseAsync(IReadOnlyList<RecordingDisk> rows, CancellationToken cancellationToken)
    {
        DriverObservation observed = await status.ReadAsync(cancellationToken);

        return observed.Hello is { } hello && !hello.Supports(DriverCapabilities.RecordingDisks)
            ? DisksInUse.OnlyTheConfigured(settings.OutputRoot)
            : DisksInUse.Of(rows, settings.OutputRoot);
    }
}
