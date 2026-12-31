using Carina.Domain.Base;

namespace Carina.Domain.Recordings;

public sealed class RecordingDiskDomainService(
    IRecordingDiskRepository disks,
    IAtomicWrite writes,
    TimeProvider timeProvider)
{
    public async Task<IReadOnlyList<RecordingDisk>> AbsorbAsync(
        IReadOnlyList<DiskSighting> seen,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(seen);

        return await writes.AllOrNothingAsync(
            async writing =>
            {
                await disks.TakeTurnAsync(writing);

                IReadOnlyList<RecordingDisk> rows = await disks.ListAsync(writing);
                RecordingDiskReconciliation due = RecordingDiskReconciliation.Of(
                    rows,
                    seen,
                    timeProvider.GetUtcNow().UtcDateTime);

                if (due.WritesNothing)
                {
                    return rows;
                }

                await disks.SaveAsync(due.Unseated, writing);
                await disks.SaveAsync(due.Seated, writing);

                return await disks.ListAsync(writing);
            },
            cancellationToken);
    }
}
