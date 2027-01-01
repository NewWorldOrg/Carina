using Carina.Api.Common;
using Carina.Domain.Driver;
using Carina.Domain.Recordings;
using Carina.Infrastructure.Recordings;

using Puppis.Contracts;

namespace Carina.Api.Services;

public sealed record StorageDestination(OutputRoot? Fixed, OutputRoot? Next);

public sealed class StorageDiskService(
    RecordingDiskBoard board,
    RecordingDiskDomainService disks,
    IRecordingDiskDriver driver,
    IDiskFolderSight sight,
    KnownRecordingDisks known,
    ReservedDiskNames reserved,
    RecordingSettings settings)
{
    private const string FromBeforeDisksWereFound =
        "The driver is from before disks were found, so only the configured output root is recorded to.";

    public async Task<ServiceResult<DiskBoard, StorageRefusal>> ListAsync(CancellationToken cancellationToken)
    {
        DiskBoardRead read = await board.ReadAsync(cancellationToken);

        return read.Board is { } standing
            ? ServiceResult<DiskBoard, StorageRefusal>.Success(standing)
            : ServiceResult<DiskBoard, StorageRefusal>.Failure(read.Said!, StorageRefusals.Of(read.Standing));
    }

    public async Task<ServiceResult<DiskLine, StorageRefusal>> UseAsync(string folder, CancellationToken cancellationToken)
    {
        if (!DiskFolder.IsUsable(folder))
        {
            return Refused(StorageRefusal.NoSuchDisk, "No disk is in a folder of that name.");
        }

        if (!await board.CanFindAsync(cancellationToken))
        {
            return Refused(StorageRefusal.NotSupported, FromBeforeDisksWereFound);
        }

        DriverCall<StorageDiskDto> prepared = await driver.PrepareDiskAsync(folder, cancellationToken);

        if (!prepared.TryGetValue(out StorageDiskDto? disk))
        {
            return Refused(Unprepared(prepared), DriverCallSaid.Of(prepared));
        }

        if (!OutputRoot.IsUsable(disk.Name) || !string.Equals(disk.Folder, folder, StringComparison.Ordinal))
        {
            return Refused(StorageRefusal.DriverRefused, $"The driver prepared the disk in {folder} without naming it.");
        }

        DiskSighting named = new(new OutputRoot(disk.Name!), new DiskFolder(folder));

        if (reserved.Holds(named.Name))
        {
            return Refused(
                StorageRefusal.CannotBeUsed,
                $"The disk in {folder} carries the name {named.Name.Value}, which this process uses for another place.");
        }

        if (disk.Problem is { } problem)
        {
            return Refused(StorageRefusal.CannotBeUsed, $"The disk in {folder} cannot be recorded to: {problem}.");
        }

        if (!await sight.SeesAsync(named.Folder, prepared: true, cancellationToken))
        {
            return Refused(
                StorageRefusal.CannotBeUsed,
                $"The driver prepared the disk in {folder}, but this process does not see that folder.");
        }

        await disks.UseAsync(named, cancellationToken);
        await known.ReadAgainAsync(cancellationToken);

        return ServiceResult<DiskLine, StorageRefusal>.Success(await board.LineAsync(named.Name, cancellationToken));
    }

    public async Task<ServiceResult<DiskLine, StorageRefusal>> SwitchAsync(
        string name,
        bool inUse,
        CancellationToken cancellationToken)
    {
        if (!OutputRoot.IsUsable(name))
        {
            return Refused(StorageRefusal.NoSuchDisk, "No disk has that name.");
        }

        if (!await board.CanFindAsync(cancellationToken))
        {
            return Refused(StorageRefusal.NotSupported, FromBeforeDisksWereFound);
        }

        OutputRoot disk = new(name);

        if (inUse && await WhyItCannotBeSwitchedOnAsync(disk, cancellationToken) is { } refusal)
        {
            return refusal;
        }

        DiskChange change = await disks.SwitchAsync(disk, inUse, await board.ConfiguredAsync(cancellationToken), cancellationToken);

        if (change.Refusal is { } refused)
        {
            return Refused(Of(refused), Said(refused, disk));
        }

        await known.ReadAgainAsync(cancellationToken);

        return ServiceResult<DiskLine, StorageRefusal>.Success(await board.LineAsync(disk, cancellationToken));
    }

    public async Task<ServiceResult<StorageDestination, StorageRefusal>> FixAsync(
        string? name,
        CancellationToken cancellationToken)
    {
        if (name is not null && !OutputRoot.IsUsable(name))
        {
            return ServiceResult<StorageDestination, StorageRefusal>.Failure("No disk has that name.", StorageRefusal.NoSuchDisk);
        }

        if (!await board.CanFindAsync(cancellationToken))
        {
            return ServiceResult<StorageDestination, StorageRefusal>.Failure(FromBeforeDisksWereFound, StorageRefusal.NotSupported);
        }

        OutputRoot? disk = name is null ? null : new OutputRoot(name);
        DiskChange change = await disks.FixAsync(disk, await board.ConfiguredAsync(cancellationToken), cancellationToken);

        if (change.Refusal is { } refused)
        {
            return ServiceResult<StorageDestination, StorageRefusal>.Failure(Said(refused, disk!), Of(refused));
        }

        return ServiceResult<StorageDestination, StorageRefusal>.Success(
            new StorageDestination(
                DisksInUse.Of(change.Rows, settings.OutputRoot).Fixed,
                (await board.ReadAsync(cancellationToken)).Board?.Next));
    }

    private async Task<ServiceResult<DiskLine, StorageRefusal>?> WhyItCannotBeSwitchedOnAsync(
        OutputRoot disk,
        CancellationToken cancellationToken)
    {
        DiskBoardRead read = await board.ReadAsync(cancellationToken);

        if (read.Board is not { } standing)
        {
            return Refused(StorageRefusals.Of(read.Standing), read.Said!);
        }

        DiskLine? line = standing.Disks.FirstOrDefault(listed => disk.Equals(listed.Name));

        if (line is null && !await board.KnowsAsync(disk, cancellationToken))
        {
            return Refused(StorageRefusal.NoSuchDisk, Said(DiskChangeRefusal.NoSuchDisk, disk));
        }

        if (line is null or { InUse: false, State: DiskState.Missing })
        {
            return Refused(
                StorageRefusal.CannotBeUsed,
                $"The disk {disk.Value} is not connected, so it cannot be recorded to.");
        }

        return line is { InUse: false, Reason: { } reason }
            ? Refused(StorageRefusal.CannotBeUsed, $"The disk {disk.Value} cannot be recorded to: {reason}.")
            : null;
    }

    private static StorageRefusal Unprepared(DriverCall<StorageDiskDto> prepared) => prepared.Problem?.Title switch
    {
        null => StorageRefusal.DriverUnreachable,
        DiskRefusalTitles.UnknownDisk => StorageRefusal.NoSuchDisk,
        DiskRefusalTitles.DiskNotUsable or DiskRefusalTitles.DiskNotWritable => StorageRefusal.CannotBeUsed,
        SessionRefusalTitles.CapabilityMissing => StorageRefusal.NotSupported,
        _ => StorageRefusal.DriverRefused,
    };

    private static StorageRefusal Of(DiskChangeRefusal refusal) => refusal switch
    {
        DiskChangeRefusal.NoSuchDisk => StorageRefusal.NoSuchDisk,
        DiskChangeRefusal.LastOne => StorageRefusal.LastOne,
        _ => StorageRefusal.CannotBeUsed,
    };

    private static string Said(DiskChangeRefusal refusal, OutputRoot disk) => refusal switch
    {
        DiskChangeRefusal.NoSuchDisk => $"No disk is named {disk.Value}.",
        DiskChangeRefusal.LastOne => $"{disk.Value} is the last disk in use, so switching it off would leave nowhere to record.",
        _ => $"{disk.Value} is not a disk in use, so new recordings cannot be fixed to it.",
    };

    private static ServiceResult<DiskLine, StorageRefusal> Refused(StorageRefusal refusal, string said)
        => ServiceResult<DiskLine, StorageRefusal>.Failure(said, refusal);
}
