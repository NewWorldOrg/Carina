namespace Carina.Domain.Recordings;

public interface IDiskFolderSight
{
    Task<bool> SeesAsync(DiskFolder folder, bool prepared, CancellationToken cancellationToken);
}
