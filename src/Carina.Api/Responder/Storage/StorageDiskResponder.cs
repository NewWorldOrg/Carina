using System.ComponentModel;

using Carina.Api.Services;
using Carina.Domain.Recordings;
using Carina.Infrastructure.Recordings;

namespace Carina.Api.Responder.Storage;

public sealed record StorageDiskMoveResponder(
    string To,
    int Total,
    int Done,
    int Failed,
    [property: Description(StorageDiskMoveResponder.WhatTheMoveIsDoing)] DiskMoveState State,
    [property: Description(StorageDiskMoveResponder.WhenItIsStopping)] bool Stopping)
{
    public const string WhatTheMoveIsDoing =
        "Moving while a recording of the disk is being copied or its old file removed, or can be at the next look. "
        + "Otherwise the one thing that the recording nearest to going on waits for: a disk that is away, that the app "
        + "does not see or that does not let go of the old file, a programme being recorded on either disk, a use of the "
        + "recording, a programme about to start, a ledger check, or the copy of a recording of another disk. A use is an "
        + "encode of the recording, or a job reading it for its pictures, captions, data broadcast, segments or encode "
        + "quality. Playing a recording does not hold its move. Ended once only failures are left.";

    public const string WhenItIsStopping =
        "Whether every recording of the disk whose move is not finished was asked to stop and is still being put away.";
}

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
