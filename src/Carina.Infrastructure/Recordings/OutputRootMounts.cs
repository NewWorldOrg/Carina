using Carina.Domain.Integrity;
using Carina.Domain.Recordings;

namespace Carina.Infrastructure.Recordings;

public sealed class OutputRootMounts : IOutputRootMounts
{
    private readonly IReadOnlyList<StorageRootPath> mounted;

    private readonly FoundDiskMounts? found;

    public OutputRootMounts(IntegritySettings configured)
    {
        ArgumentNullException.ThrowIfNull(configured);

        mounted = configured.OutputRoots;
    }

    public OutputRootMounts(IntegritySettings configured, FoundDiskMounts found)
        : this(configured)
    {
        ArgumentNullException.ThrowIfNull(found);

        this.found = found;
    }

    public RecordingReads Reads { get; } = new();

    public IReadOnlyList<StorageRootPath> All()
        => found is null
            ? mounted
            : [.. mounted, .. found.All().Where(disk => Configured(disk.Root) is null)];

    public string? WhereIs(OutputRoot root)
    {
        ArgumentNullException.ThrowIfNull(root);

        return Configured(root) ?? found?.WhereIs(root);
    }

    public Task<OutputRootSecondLook> LookAgainAsync(OutputRoot root, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(root);

        string? configured = Configured(root);

        return configured is not null || found is null
            ? Task.FromResult(OutputRootSecondLook.NotAsked(configured))
            : found.LookAgainAsync(root, cancellationToken);
    }

    private string? Configured(OutputRoot root)
        => mounted.FirstOrDefault(candidate => candidate.Root.Equals(root))?.Path;
}
