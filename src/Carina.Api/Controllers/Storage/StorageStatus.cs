using Carina.Api.Services;

namespace Carina.Api.Controllers.Storage;

public static class StorageStatus
{
    public static int Of(StorageRefusal refusal) => refusal switch
    {
        StorageRefusal.NoSuchDisk or StorageRefusal.NoSuchRecording => StatusCodes.Status404NotFound,
        StorageRefusal.DriverRefused => StatusCodes.Status502BadGateway,
        StorageRefusal.DriverUnreachable => StatusCodes.Status503ServiceUnavailable,
        _ => StatusCodes.Status409Conflict,
    };
}
