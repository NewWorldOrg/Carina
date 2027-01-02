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

    public async Task<IReadOnlyList<RecordingDisk>> SetAsideAsync(
        ReservedDiskNames reserved,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(reserved);

        return await writes.AllOrNothingAsync(
            async writing =>
            {
                await disks.TakeTurnAsync(writing);

                IReadOnlyList<RecordingDisk> rows = await disks.ListAsync(writing);
                DateTime now = timeProvider.GetUtcNow().UtcDateTime;
                RecordingDisk[] due =
                [
                    .. rows.Where(row => row.InUse && reserved.SetsAside(row.Name)).Select(row => row.Switched(false, now)),
                ];

                if (due.Length is 0)
                {
                    return rows;
                }

                await disks.SaveAsync(due, writing);

                return await disks.ListAsync(writing);
            },
            cancellationToken);
    }

    public async Task<DiskChange> UseAsync(DiskSighting named, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(named);

        return await writes.AllOrNothingAsync(
            async writing =>
            {
                await disks.TakeTurnAsync(writing);

                IReadOnlyList<RecordingDisk> rows = await disks.ListAsync(writing);
                DateTime now = timeProvider.GetUtcNow().UtcDateTime;
                RecordingDiskReconciliation due = RecordingDiskReconciliation.Of(rows, [named], now);
                RecordingDisk seated = due.Seated.FirstOrDefault() ?? rows.First(row => row.Name.Equals(named.Name));

                if (due.WritesNothing && seated.InUse)
                {
                    return DiskChange.Made(rows);
                }

                await disks.SaveAsync(due.Unseated, writing);
                await disks.SaveAsync([seated.Switched(true, now)], writing);

                return DiskChange.Made(await disks.ListAsync(writing));
            },
            cancellationToken);
    }

    public async Task<DiskChange> SwitchAsync(
        OutputRoot name,
        bool inUse,
        ConfiguredRoots configured,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(configured);

        return await writes.AllOrNothingAsync(
            async writing =>
            {
                await disks.TakeTurnAsync(writing);

                IReadOnlyList<RecordingDisk> rows = await disks.ListAsync(writing);
                DateTime now = timeProvider.GetUtcNow().UtcDateTime;
                RecordingDisk? row = Known(rows, name, configured, now);

                if (row is null)
                {
                    return DiskChange.Refused(DiskChangeRefusal.NoSuchDisk, rows);
                }

                if (row.InUse == inUse)
                {
                    return DiskChange.Made(rows);
                }

                if (!inUse && DisksInUse.Of(rows, configured.ByDefault).Roots.All(name.Equals))
                {
                    return DiskChange.Refused(DiskChangeRefusal.LastOne, rows);
                }

                await disks.SaveAsync([row.Switched(inUse, now)], writing);

                return DiskChange.Made(await disks.ListAsync(writing));
            },
            cancellationToken);
    }

    public async Task<DiskChange> FixAsync(
        OutputRoot? name,
        ConfiguredRoots configured,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(configured);

        return await writes.AllOrNothingAsync(
            async writing =>
            {
                await disks.TakeTurnAsync(writing);

                IReadOnlyList<RecordingDisk> rows = await disks.ListAsync(writing);
                DateTime now = timeProvider.GetUtcNow().UtcDateTime;
                RecordingDisk? row = name is null ? null : Known(rows, name, configured, now);

                if (Refusal(name, row) is { } refusal)
                {
                    return DiskChange.Refused(refusal, rows);
                }

                RecordingDisk[] due =
                [
                    .. rows.Where(other => other.Fixed && !other.Name.Equals(name)).Select(other => other.Pinned(false, now)),
                    .. row is { Fixed: false } ? [row.Pinned(true, now)] : Array.Empty<RecordingDisk>(),
                ];

                if (due.Length is 0)
                {
                    return DiskChange.Made(rows);
                }

                await disks.SaveAsync(due, writing);

                return DiskChange.Made(await disks.ListAsync(writing));
            },
            cancellationToken);
    }

    private static DiskChangeRefusal? Refusal(OutputRoot? name, RecordingDisk? row)
    {
        if (name is null)
        {
            return null;
        }

        if (row is null)
        {
            return DiskChangeRefusal.NoSuchDisk;
        }

        return row.InUse ? null : DiskChangeRefusal.CannotBeUsed;
    }

    private static RecordingDisk? Known(
        IReadOnlyList<RecordingDisk> rows,
        OutputRoot name,
        ConfiguredRoots configured,
        DateTime at)
    {
        if (rows.FirstOrDefault(row => row.Name.Equals(name)) is { } row)
        {
            return row;
        }

        return configured.Holds(name) ? RecordingDisk.Configured(name, name.Equals(configured.ByDefault), at) : null;
    }
}
