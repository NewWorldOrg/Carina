using Carina.Api.Services;
using Carina.Domain.Recordings;
using Carina.Infrastructure.Recordings;

namespace Carina.Api.Responder.Storage;

public sealed record StorageDiskMoveResponder(
    string To,
    int Total,
    int Done,
    int Failed,
    DiskMoveState State,
    bool Stopping);

public sealed record StorageDiskResponder(
    string? Name,
    string? Folder,
    bool InUse,
    DiskState State,
    DiskReason? Reason,
    long FreeBytes,
    long TotalBytes,
    int Recordings,
    long RecordingBytes,
    int RecordingsInFlight,
    StorageDiskMoveResponder? Move)
{
    public static StorageDiskResponder Of(DiskLine line)
    {
        ArgumentNullException.ThrowIfNull(line);

        return new StorageDiskResponder(
            line.Name?.Value,
            line.Folder,
            line.InUse,
            line.State,
            line.Reason,
            line.FreeBytes,
            line.TotalBytes,
            line.Recordings,
            line.RecordingBytes,
            line.RecordingsInFlight,
            line.Move is { } move
                ? new StorageDiskMoveResponder(
                    move.To.Value,
                    move.Total,
                    move.Done,
                    move.Failed,
                    move.State,
                    move.Stopping)
                : null);
    }
}

public sealed record StorageDisksResponder(
    bool CanFind,
    string? Fixed,
    string? Next,
    IReadOnlyList<StorageDiskResponder> Disks)
{
    public static StorageDisksResponder Of(DiskBoard board)
    {
        ArgumentNullException.ThrowIfNull(board);

        return new StorageDisksResponder(
            board.CanFind,
            board.Fixed?.Value,
            board.Next?.Value,
            [.. board.Disks.Select(StorageDiskResponder.Of)]);
    }
}

public sealed record StorageDestinationResponder(string? Fixed, string? Next)
{
    public static StorageDestinationResponder Of(StorageDestination destination)
    {
        ArgumentNullException.ThrowIfNull(destination);

        return new StorageDestinationResponder(destination.Fixed?.Value, destination.Next?.Value);
    }
}

public sealed record StorageRefusedResponder(StorageRefusal Refusal)
{
    public static StorageRefusedResponder Of(StorageRefusal refusal) => new(refusal);
}
