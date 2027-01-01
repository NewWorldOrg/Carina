using Carina.Api.Common;
using Carina.Domain.Recordings;
using Carina.Infrastructure.Recordings;

namespace Carina.Api.Services;

public sealed record RecordingMovesPlanned(MovePlan Plan, IReadOnlyDictionary<OutputRoot, string> Folders);

public sealed record RecordingMovesStopped(OutputRoot From, int Stopped);

public sealed class RecordingMoveService(
    MoveTargets targets,
    RecordingMoveDomainService moves,
    RecordingDiskBoard board,
    IRecordingDiskRepository disks,
    IRecordingMoveRepository rows)
{
    public async Task<ServiceResult<RecordingMovesPlanned, StorageRefusal>> PlanAsync(
        MoveWish wish,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(wish);

        MoveTargetsRead read = await targets.ReadAsync(cancellationToken);

        if (read.Standing is not MoveTargetsStanding.Read)
        {
            return Unread<RecordingMovesPlanned>(read.Standing);
        }

        if (wish.From is { } from && !await board.KnowsAsync(from, cancellationToken))
        {
            return NoSuchDisk<RecordingMovesPlanned>(from);
        }

        if (await moves.PlanAsync(wish, read.Targets, cancellationToken) is not { } plan)
        {
            return ServiceResult<RecordingMovesPlanned, StorageRefusal>.Failure(
                Said(MoveRefusal.NoSuchRecording),
                StorageRefusal.NoSuchRecording);
        }

        Dictionary<OutputRoot, string> folders = (await disks.ListAsync(cancellationToken))
            .Where(row => row.Folder is not null)
            .ToDictionary(row => row.Name, row => row.Folder!.Value);

        return ServiceResult<RecordingMovesPlanned, StorageRefusal>.Success(new RecordingMovesPlanned(plan, folders));
    }

    public async Task<ServiceResult<MoveAsked, StorageRefusal>> AskAsync(
        MoveWish wish,
        OutputRoot to,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(wish);
        ArgumentNullException.ThrowIfNull(to);

        MoveTargetsRead read = await targets.ReadAsync(cancellationToken);

        if (read.Standing is not MoveTargetsStanding.Read)
        {
            return Unread<MoveAsked>(read.Standing);
        }

        OutputRoot[] named = wish.From is { } from ? [from, to] : [to];

        if (await UnknownAsync(named, cancellationToken) is { } unknown)
        {
            return NoSuchDisk<MoveAsked>(unknown);
        }

        MoveAsked asked = await moves.AskAsync(wish, to, read.Targets, cancellationToken);

        return asked.Refusal is { } refusal
            ? ServiceResult<MoveAsked, StorageRefusal>.Failure(Said(refusal), Of(refusal))
            : ServiceResult<MoveAsked, StorageRefusal>.Success(asked);
    }

    public async Task<ServiceResult<RecordingMovesStopped, StorageRefusal>> StopAsync(
        OutputRoot from,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(from);

        int stopped = await moves.StopAsync(from, cancellationToken);

        if (stopped is 0 && !await LeftOrKnownAsync(from, cancellationToken))
        {
            return NoSuchDisk<RecordingMovesStopped>(from);
        }

        return ServiceResult<RecordingMovesStopped, StorageRefusal>.Success(new RecordingMovesStopped(from, stopped));
    }

    private async Task<OutputRoot?> UnknownAsync(IReadOnlyList<OutputRoot> named, CancellationToken cancellationToken)
    {
        foreach (OutputRoot disk in named)
        {
            if (!await board.KnowsAsync(disk, cancellationToken))
            {
                return disk;
            }
        }

        return null;
    }

    private async Task<bool> LeftOrKnownAsync(OutputRoot from, CancellationToken cancellationToken)
        => (await rows.ListAsync(cancellationToken)).Any(row => row.From.Equals(from))
            || await board.KnowsAsync(from, cancellationToken);

    private static ServiceResult<T, StorageRefusal> Unread<T>(MoveTargetsStanding standing)
        => ServiceResult<T, StorageRefusal>.Failure(
            standing switch
            {
                MoveTargetsStanding.NotSupported
                    => "The driver is from before recordings were moved, so nothing is moved between disks.",
                MoveTargetsStanding.DriverUnreachable => "The driver did not answer how much room the disks have.",
                _ => "The driver would not say how much room the disks have.",
            },
            StorageRefusals.Of(standing));

    private static ServiceResult<T, StorageRefusal> NoSuchDisk<T>(OutputRoot disk)
        => ServiceResult<T, StorageRefusal>.Failure($"No disk is named {disk.Value}.", StorageRefusal.NoSuchDisk);

    private static StorageRefusal Of(MoveRefusal refusal) => refusal switch
    {
        MoveRefusal.NoSuchRecording => StorageRefusal.NoSuchRecording,
        MoveRefusal.NoRoom => StorageRefusal.NoRoom,
        MoveRefusal.AnotherTarget => StorageRefusal.AnotherTarget,
        MoveRefusal.BeingThrownAway => StorageRefusal.BeingDiscarded,
        _ => StorageRefusal.CannotBeUsed,
    };

    private static string Said(MoveRefusal refusal) => refusal switch
    {
        MoveRefusal.NoSuchRecording => "One of the recordings asked about is not there.",
        MoveRefusal.NoRoom => "The disk to move to does not have room for what was asked.",
        MoveRefusal.AnotherTarget => "Recordings on that disk are already being moved to another disk.",
        MoveRefusal.BeingThrownAway => "One of the recordings asked about is being thrown away, so it is not moved.",
        _ => "The disk to move to is not one that is in use and can be written to.",
    };
}
