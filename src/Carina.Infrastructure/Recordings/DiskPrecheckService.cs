using Carina.Domain.Driver;
using Carina.Domain.DriverStatus;
using Carina.Domain.Recordings;
using Carina.Domain.Reservations;

using Puppis.Contracts;

namespace Carina.Infrastructure.Recordings;

public sealed class DiskPrecheckService(StorageMonitor storage, IDriverStatusReader status, RecordingSettings settings)
{
    public static readonly TimeSpan FreshForAStart = TimeSpan.FromSeconds(5);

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

        return RecordingPlacement.Of(
            await InUseAsync(rows, cancellationToken),
            Read(await storage.ReadNoOlderThanAsync(FreshForAStart, cancellationToken)),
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
            Read(await storage.ReadAsync(cancellationToken)),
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

    private DiskReadings Read(DriverCall<IReadOnlyList<StorageRootDto>> answer)
        => new(answer.TryGetValue(out IReadOnlyList<StorageRootDto>? roots) ? roots : null, storage.LastMeasured);

    private async Task<DisksInUse> InUseAsync(IReadOnlyList<RecordingDisk> rows, CancellationToken cancellationToken)
    {
        DriverObservation observed = await status.ReadAsync(cancellationToken);

        return observed.Hello is { } hello && !hello.Supports(DriverCapabilities.RecordingDisks)
            ? DisksInUse.OnlyTheConfigured(settings.OutputRoot)
            : DisksInUse.Of(rows, settings.OutputRoot);
    }
}
