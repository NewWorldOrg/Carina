namespace Carina.Domain.Recordings;

public interface IRecordingDiskRepository
{
    Task TakeTurnAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<RecordingDisk>> ListAsync(CancellationToken cancellationToken);

    Task SaveAsync(IReadOnlyList<RecordingDisk> disks, CancellationToken cancellationToken);

    Task<IReadOnlyList<DiskTally>> TallyAsync(CancellationToken cancellationToken);
}
