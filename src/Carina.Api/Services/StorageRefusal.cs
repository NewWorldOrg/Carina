using Carina.Infrastructure.Recordings;

namespace Carina.Api.Services;

public enum StorageRefusal
{
    NoSuchDisk = 1,

    NoSuchRecording = 2,

    CannotBeUsed = 3,

    LastOne = 4,

    NoRoom = 5,

    AnotherTarget = 6,

    NotSupported = 7,

    DriverRefused = 8,

    DriverUnreachable = 9,

    BeingDiscarded = 10,
}

public static class StorageRefusals
{
    public static StorageRefusal Of(DiskBoardStanding standing)
        => standing is DiskBoardStanding.DriverUnreachable ? StorageRefusal.DriverUnreachable : StorageRefusal.DriverRefused;

    public static StorageRefusal Of(MoveTargetsStanding standing) => standing switch
    {
        MoveTargetsStanding.NotSupported => StorageRefusal.NotSupported,
        MoveTargetsStanding.DriverUnreachable => StorageRefusal.DriverUnreachable,
        _ => StorageRefusal.DriverRefused,
    };
}
