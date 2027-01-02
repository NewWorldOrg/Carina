using Carina.Domain.Recordings;

namespace Carina.TestSupport;

public sealed class HeldRecordingDisks : IRecordingDiskRepository
{
    private readonly Lock gate = new();

    private readonly Dictionary<OutputRoot, RecordingDisk> held = [];

    public int Turns { get; private set; }

    public int Saves { get; private set; }

    public int Reads { get; private set; }

    public Exception? FailingToRead { get; set; }

    public IReadOnlyList<DiskTally> Tallies { get; set; } = [];

    public void Hold(params RecordingDisk[] disks)
    {
        lock (gate)
        {
            foreach (RecordingDisk disk in disks)
            {
                held[disk.Name] = disk;
            }
        }
    }

    public Task TakeTurnAsync(CancellationToken cancellationToken)
    {
        lock (gate)
        {
            Turns++;
        }

        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<RecordingDisk>> ListAsync(CancellationToken cancellationToken)
    {
        lock (gate)
        {
            Reads++;

            if (FailingToRead is { } failure)
            {
                return Task.FromException<IReadOnlyList<RecordingDisk>>(failure);
            }

            return Task.FromResult<IReadOnlyList<RecordingDisk>>(
                [.. held.Values.OrderBy(disk => disk.Name.Value, StringComparer.Ordinal)]);
        }
    }

    public Task SaveAsync(IReadOnlyList<RecordingDisk> disks, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(disks);

        lock (gate)
        {
            Saves++;

            foreach (RecordingDisk disk in disks)
            {
                RefuseAFolderAnotherRowHolds(disk);
                held[disk.Name] = disk;
            }
        }

        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<DiskTally>> TallyAsync(CancellationToken cancellationToken) => Task.FromResult(Tallies);

    private void RefuseAFolderAnotherRowHolds(RecordingDisk disk)
    {
        if (disk.Folder is { } folder
            && held.Values.Any(other => !other.Name.Equals(disk.Name) && folder.Equals(other.Folder)))
        {
            throw new InvalidOperationException(
                $"The folder '{folder.Value}' is held by another row, as the unique index of the table would say.");
        }
    }
}
