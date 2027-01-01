using Carina.Domain.Recordings;

namespace Carina.TestSupport;

public sealed class HeldDiskFolderSight : IDiskFolderSight
{
    public HashSet<string> Hidden { get; } = new(StringComparer.Ordinal);

    public HashSet<string> Silent { get; } = new(StringComparer.Ordinal);

    public List<(string Folder, bool Prepared)> Asked { get; } = [];

    public Task<bool> SeesAsync(DiskFolder folder, bool prepared, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(folder);

        lock (Asked)
        {
            Asked.Add((folder.Value, prepared));
        }

        return Silent.Contains(folder.Value)
            ? new TaskCompletionSource<bool>().Task
            : Task.FromResult(!Hidden.Contains(folder.Value));
    }
}
