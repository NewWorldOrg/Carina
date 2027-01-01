using Carina.Domain.Integrity;
using Carina.Domain.Recordings;

namespace Carina.TestSupport;

public sealed class HeldOutputRootMounts : IOutputRootMounts
{
    private IReadOnlyList<StorageRootPath> held = [];

    public Func<OutputRoot, OutputRootSecondLook>? SecondLook { get; set; }

    public List<OutputRoot> LookedAgainAt { get; } = [];

    public RecordingReads Reads { get; } = new();

    public void Hold(params StorageRootPath[] mounted) => held = [.. mounted];

    public IReadOnlyList<StorageRootPath> All() => held;

    public string? WhereIs(OutputRoot root)
    {
        ArgumentNullException.ThrowIfNull(root);

        return held.FirstOrDefault(candidate => candidate.Root.Equals(root))?.Path;
    }

    public Task<OutputRootSecondLook> LookAgainAsync(OutputRoot root, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(root);

        LookedAgainAt.Add(root);

        return Task.FromResult(SecondLook?.Invoke(root) ?? OutputRootSecondLook.NotAsked(WhereIs(root)));
    }
}
