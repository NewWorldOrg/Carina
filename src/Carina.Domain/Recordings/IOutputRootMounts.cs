using Carina.Domain.Integrity;

namespace Carina.Domain.Recordings;

public interface IOutputRootMounts
{
    IReadOnlyList<StorageRootPath> All();

    string? WhereIs(OutputRoot root);

    Task<OutputRootSecondLook> LookAgainAsync(OutputRoot root, CancellationToken cancellationToken);
}
