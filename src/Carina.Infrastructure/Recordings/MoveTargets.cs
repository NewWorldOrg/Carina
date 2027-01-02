using Carina.Domain.Driver;
using Carina.Domain.DriverStatus;
using Carina.Domain.Recordings;

using Puppis.Contracts;

namespace Carina.Infrastructure.Recordings;

public enum MoveTargetsStanding
{
    Read = 1,

    NotSupported = 2,

    DriverRefused = 3,

    DriverUnreachable = 4,
}

public sealed record MoveTargetsRead(MoveTargetsStanding Standing, IReadOnlyList<MoveTarget> Targets)
{
    public static MoveTargetsRead Without(MoveTargetsStanding standing) => new(standing, []);
}

public sealed class MoveTargets(
    StorageMonitor storage,
    IDriverStatusReader status,
    IRecordingDiskRepository disks,
    IRecordingRepository recordings,
    IOutputRootMounts mounts,
    IDiskFolderSight sight,
    RecordingSettings settings,
    TimeProvider clock)
{
    public async Task<MoveTargetsRead> ReadAsync(CancellationToken cancellationToken)
    {
        DriverObservation observed = await status.ReadAsync(cancellationToken);

        if (observed.Hello is { } hello && !hello.Supports(DriverCapabilities.RecordingDisks))
        {
            return MoveTargetsRead.Without(MoveTargetsStanding.NotSupported);
        }

        DriverCall<IReadOnlyList<StorageRootDto>> answer =
            await storage.ReadNoOlderThanAsync(DiskPrecheckService.FreshForAStart, cancellationToken);

        if (!answer.TryGetValue(out IReadOnlyList<StorageRootDto>? measured))
        {
            return MoveTargetsRead.Without(
                answer.Problem is null ? MoveTargetsStanding.DriverUnreachable : MoveTargetsStanding.DriverRefused);
        }

        DisksInUse inUse = DisksInUse.Of(await disks.ListAsync(cancellationToken), settings.OutputRoot);
        IReadOnlyList<Recording> written = await recordings.ListInFlightAsync(cancellationToken);
        DateTime now = clock.GetUtcNow().UtcDateTime;

        List<MoveTarget> targets = [];

        foreach (OutputRoot disk in inUse.Roots)
        {
            if (await TargetAsync(disk, measured, written, now, cancellationToken) is { } target)
            {
                targets.Add(target);
            }
        }

        return new MoveTargetsRead(MoveTargetsStanding.Read, targets);
    }

    private async Task<MoveTarget?> TargetAsync(
        OutputRoot disk,
        IReadOnlyList<StorageRootDto> measured,
        IReadOnlyList<Recording> written,
        DateTime now,
        CancellationToken cancellationToken)
    {
        if (StorageRoots.Find(measured, disk.Value) is not { Writable: true, TotalBytes: > 0 } room
            || mounts.WhereIs(disk) is null
            || !await IsSeenAsync(room, cancellationToken))
        {
            return null;
        }

        Int128 stillToBeWritten = Int128.Zero;

        foreach (Recording recording in written.Where(recording => recording.OutputRoot.Equals(disk)))
        {
            stillToBeWritten += RecordingDemand
                .AtTheHeaviestRate(recording.ExpectedWindowStart, recording.ExpectedWindowEnd)
                .HeaviestBytes(now);
        }

        return new MoveTarget(disk, room.FreeBytes, stillToBeWritten);
    }

    private async Task<bool> IsSeenAsync(StorageRootDto room, CancellationToken cancellationToken)
    {
        if (room.Folder is null)
        {
            return true;
        }

        return DiskFolder.IsUsable(room.Folder)
            && await sight.SeesAsync(new DiskFolder(room.Folder), prepared: true, cancellationToken);
    }
}
