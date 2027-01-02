using Carina.Domain.Driver;

using Puppis.Contracts;

namespace Carina.TestSupport;

public sealed class HeardDiskAnswers : IDiskAnswerHook
{
    public List<IReadOnlyList<StorageRootDto>> Storage { get; } = [];

    public List<IReadOnlyList<StorageDiskDto>> Disks { get; } = [];

    public Task StorageAnsweredAsync(IReadOnlyList<StorageRootDto> answered, CancellationToken cancellationToken)
    {
        Storage.Add(answered);

        return Task.CompletedTask;
    }

    public Task DisksAnsweredAsync(IReadOnlyList<StorageDiskDto> answered, CancellationToken cancellationToken)
    {
        Disks.Add(answered);

        return Task.CompletedTask;
    }
}
