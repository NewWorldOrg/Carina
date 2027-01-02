using Carina.Domain.Integrity;
using Carina.Domain.Recordings;

using Puppis.Contracts;

namespace Carina.Infrastructure.Recordings;

public sealed class DisksInSight(IDiskFolderSight sight, IntegritySettings mounted)
{
    public async Task<IReadOnlySet<string>> FoldersAsync(
        IReadOnlyList<StorageDiskDto> found,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(found);

        StorageDiskDto[] asked = [.. found.Where(disk => DiskFolder.IsUsable(disk.Folder))];
        bool[] seen = await Task.WhenAll(asked.Select(disk => sight.SeesAsync(
            new DiskFolder(disk.Folder),
            disk.Name is not null,
            cancellationToken)));

        return asked.Where((_, index) => seen[index]).Select(disk => disk.Folder).ToHashSet(StringComparer.Ordinal);
    }

    public IReadOnlySet<OutputRoot> Roots(IReadOnlyList<StorageDiskDto> found, IReadOnlySet<string> folders)
    {
        ArgumentNullException.ThrowIfNull(found);
        ArgumentNullException.ThrowIfNull(folders);

        return mounted.OutputRoots
            .Select(root => root.Root)
            .Concat(found
                .Where(disk => OutputRoot.IsUsable(disk.Name) && folders.Contains(disk.Folder))
                .Select(disk => new OutputRoot(disk.Name!)))
            .ToHashSet();
    }
}
