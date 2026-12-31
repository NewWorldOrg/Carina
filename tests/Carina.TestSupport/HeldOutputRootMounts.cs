using Carina.Domain.Integrity;
using Carina.Domain.Recordings;

namespace Carina.TestSupport;

public sealed class HeldOutputRootMounts : IOutputRootMounts
{
    private IReadOnlyList<StorageRootPath> held = [];

    public void Hold(params StorageRootPath[] mounted) => held = [.. mounted];

    public IReadOnlyList<StorageRootPath> All() => held;

    public string? WhereIs(OutputRoot root)
    {
        ArgumentNullException.ThrowIfNull(root);

        return held.FirstOrDefault(candidate => candidate.Root.Equals(root))?.Path;
    }
}
