using Carina.Domain.Integrity;
using Carina.Domain.Recordings;

namespace Carina.Infrastructure.Recordings;

public sealed class OutputRootMounts : IOutputRootMounts
{
    private readonly IReadOnlyList<StorageRootPath> mounted;

    public OutputRootMounts(IntegritySettings configured)
    {
        ArgumentNullException.ThrowIfNull(configured);

        mounted = configured.OutputRoots;
    }

    public IReadOnlyList<StorageRootPath> All() => mounted;

    public string? WhereIs(OutputRoot root)
    {
        ArgumentNullException.ThrowIfNull(root);

        return mounted.FirstOrDefault(candidate => candidate.Root.Equals(root))?.Path;
    }
}
