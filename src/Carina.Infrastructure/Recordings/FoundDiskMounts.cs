using Carina.Domain.Driver;
using Carina.Domain.DriverStatus;
using Carina.Domain.Integrity;
using Carina.Domain.Recordings;

using Puppis.Contracts;

namespace Carina.Infrastructure.Recordings;

public sealed class FoundDiskMounts(
    KnownRecordingDisks disks,
    ReservedDiskNames reserved,
    RecordingSettings recording,
    IDriverClient driver,
    IDriverStatusReader status,
    TimeProvider timeProvider)
{
    public static readonly TimeSpan RestBetweenLooks = TimeSpan.FromMinutes(1);

    private readonly SemaphoreSlim gate = new(1, 1);

    private IReadOnlyList<DiskSighting>? lastSeen;

    private DateTimeOffset? lookedAt;

    public IReadOnlyList<StorageRootPath> All()
        => [.. Resolved().Select(disk => new StorageRootPath(disk.Name, disk.Folder!.RoomUnder(recording.DisksFolder)))];

    public string? WhereIs(OutputRoot root)
    {
        ArgumentNullException.ThrowIfNull(root);

        return Resolved().FirstOrDefault(disk => disk.Name.Equals(root))?.Folder?.RoomUnder(recording.DisksFolder);
    }

    public async Task<OutputRootSecondLook> LookAgainAsync(OutputRoot root, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(root);

        if (reserved.Holds(root))
        {
            return OutputRootSecondLook.NotAsked(null);
        }

        DriverObservation observed = await status.ReadAsync(cancellationToken);

        if (observed.Connection is DriverConnection.NotConnected || observed.Hello is not { } hello)
        {
            return OutputRootSecondLook.Unanswered;
        }

        if (!hello.Supports(DriverCapabilities.RecordingDisks))
        {
            return OutputRootSecondLook.NotAsked(WhereIs(root));
        }

        if (await SeenAsync(cancellationToken) is not { } seen)
        {
            return OutputRootSecondLook.Unanswered;
        }

        return seen.FirstOrDefault(sighting => sighting.Name.Equals(root)) is { } named
            ? OutputRootSecondLook.Seen(named.Folder.RoomUnder(recording.DisksFolder))
            : OutputRootSecondLook.Unseen;
    }

    private IEnumerable<RecordingDisk> Resolved()
        => disks.Held.Where(disk => disk.Folder is not null && !reserved.Holds(disk.Name));

    private async Task<IReadOnlyList<DiskSighting>?> SeenAsync(CancellationToken cancellationToken)
    {
        await gate.WaitAsync(cancellationToken);

        try
        {
            DateTimeOffset now = timeProvider.GetUtcNow();

            if (lookedAt is { } before && now - before < RestBetweenLooks)
            {
                return lastSeen;
            }

            DriverCall<IReadOnlyList<StorageRootDto>> answer = await driver.GetStorageAsync(cancellationToken);

            lookedAt = now;
            lastSeen = null;

            if (!answer.TryGetValue(out IReadOnlyList<StorageRootDto>? answered))
            {
                return null;
            }

            await disks.StorageAnsweredAsync(answered, cancellationToken);
            lastSeen = DiskSightings.In(answered);

            return lastSeen;
        }
        finally
        {
            gate.Release();
        }
    }
}
