using Puppis.Contracts;

namespace Carina.Domain.Driver;

public interface IDiskAnswerHook
{
    Task StorageAnsweredAsync(IReadOnlyList<StorageRootDto> answered, CancellationToken cancellationToken);

    Task DisksAnsweredAsync(IReadOnlyList<StorageDiskDto> answered, CancellationToken cancellationToken);
}
