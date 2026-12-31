using Puppis.Contracts;

namespace Carina.Domain.Recordings;

public sealed record DiskSighting(OutputRoot Name, DiskFolder Folder);

public static class DiskSightings
{
    public static IReadOnlyList<DiskSighting> In(IReadOnlyList<StorageRootDto> storage)
    {
        ArgumentNullException.ThrowIfNull(storage);

        return Read([.. storage.Select(root => new Answered(root?.Name, root?.Folder, false))]);
    }

    public static IReadOnlyList<DiskSighting> In(IReadOnlyList<StorageDiskDto> disks)
    {
        ArgumentNullException.ThrowIfNull(disks);

        return Read(
        [
            .. disks.Select(disk => new Answered(disk?.Name, disk?.Folder, disk?.Problem is DiskProblems.NameUsedTwice)),
        ]);
    }

    private static IReadOnlyList<DiskSighting> Read(IReadOnlyList<Answered> answered)
    {
        HashSet<string> leadingToNoOneDisk = new(
            answered
                .Where(disk => disk.Name is not null)
                .GroupBy(disk => disk.Name!, StringComparer.Ordinal)
                .Where(sameName => sameName.Count() > 1 || sameName.Any(disk => disk.NameUsedTwice))
                .Select(sameName => sameName.Key),
            StringComparer.Ordinal);

        return
        [
            .. answered
                .Where(disk => OutputRoot.IsUsable(disk.Name) && DiskFolder.IsUsable(disk.Folder))
                .Where(disk => !leadingToNoOneDisk.Contains(disk.Name!))
                .DistinctBy(disk => disk.Folder, StringComparer.Ordinal)
                .Select(disk => new DiskSighting(new OutputRoot(disk.Name!), new DiskFolder(disk.Folder!))),
        ];
    }

    private sealed record Answered(string? Name, string? Folder, bool NameUsedTwice);
}
