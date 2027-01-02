using Puppis.Contracts;

namespace Carina.Domain.Driver;

public interface IRecordingDiskDriver
{
    Task<DriverCall<StorageDiskDto>> PrepareDiskAsync(string folder, CancellationToken cancellationToken);
}
