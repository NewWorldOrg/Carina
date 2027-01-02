using Puppis.Contracts;

namespace Carina.Domain.Driver;

public interface IRecordingMoveDriver
{
    Task<DriverCall<RecordingMoveDto>> BeginMoveAsync(RecordingMoveRequest request, CancellationToken cancellationToken);

    Task<DriverCall<IReadOnlyList<RecordingMoveDto>>> GetMovesAsync(CancellationToken cancellationToken);

    Task<DriverCall<IReadOnlyList<RecordingMoveDto>>> StopMovesAsync(CancellationToken cancellationToken);

    Task<DriverCall<IReadOnlyList<StorageRootDto>>> GetStorageAsync(CancellationToken cancellationToken);

    Task<DriverCall<IReadOnlyList<StorageDiskDto>>> GetDisksAsync(CancellationToken cancellationToken);

    Task<DriverCall<RecordingErasedDto>> EraseMoveSourceAsync(
        string recordingId,
        string from,
        string to,
        CancellationToken cancellationToken);
}
