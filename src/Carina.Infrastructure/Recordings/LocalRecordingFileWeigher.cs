using Carina.Domain.Recordings;

using Microsoft.Extensions.Logging;

namespace Carina.Infrastructure.Recordings;

public sealed class LocalRecordingFileWeigher(
    IOutputRootMounts mounts,
    BoundedDiskReads reads,
    ILogger<LocalRecordingFileWeigher> logger) : IRecordingFileWeigher
{
    public async Task<FileWeighing> WeighAsync(
        OutputRoot root,
        RecordingFileName fileName,
        CancellationToken cancellationToken)
    {
        BoundedRead<long?> read = await ReadAsync(root, fileName, found => found.Length, cancellationToken);

        return read.Answered ? FileWeighing.Of(read.Value) : FileWeighing.Unanswered;
    }

    public async Task<DateTime?> LastWrittenAsync(
        OutputRoot root,
        RecordingFileName fileName,
        CancellationToken cancellationToken)
        => (await ReadAsync(root, fileName, found => found.LastWriteTimeUtc, cancellationToken)).Value;

    private async Task<BoundedRead<T?>> ReadAsync<T>(
        OutputRoot root,
        RecordingFileName fileName,
        Func<FileInfo, T> reading,
        CancellationToken cancellationToken)
        where T : struct
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(fileName);
        cancellationToken.ThrowIfCancellationRequested();

        if (mounts.WhereIs(root) is not { } held)
        {
            return await ReadWhereTheDriverSaysAsync(root, fileName, null, reading, cancellationToken);
        }

        BoundedRead<T?> first = await ReadUnderAsync(root, fileName, held, reading, cancellationToken);

        return first is { Answered: true, Value: null }
            ? await ReadWhereTheDriverSaysAsync(root, fileName, held, reading, cancellationToken)
            : first;
    }

    private async Task<BoundedRead<T?>> ReadWhereTheDriverSaysAsync<T>(
        OutputRoot root,
        RecordingFileName fileName,
        string? lookedUnder,
        Func<FileInfo, T> reading,
        CancellationToken cancellationToken)
        where T : struct
    {
        OutputRootSecondLook look = await mounts.LookAgainAsync(root, cancellationToken);

        if (lookedUnder is not null && look.Standing is SecondLookStanding.Unanswered)
        {
            logger.LogWarning(
                "The file {File} is not where the table places output root {Root} and the driver did not say where "
                + "that disk is now, so the file is read as unanswered rather than as not there.",
                fileName.Value,
                root.Value);

            return default;
        }

        if (look is { Standing: SecondLookStanding.Seen, Path: { } placed }
            && !await IsSeenFromHereAsync(root, placed, cancellationToken))
        {
            logger.LogDebug(
                "The driver sees the disk of output root {Root} and this process does not see its folder, so the file "
                + "{File} is read as unanswered rather than as not there.",
                root.Value,
                fileName.Value);

            return default;
        }

        if (look.Path is { } now && !string.Equals(now, lookedUnder, StringComparison.Ordinal))
        {
            return await ReadUnderAsync(root, fileName, now, reading, cancellationToken);
        }

        if (lookedUnder is null)
        {
            logger.LogWarning(
                "Output root {Root} is named by the ledger and nothing tells this process where it is mounted, "
                + "so the file {File} under it cannot be read.",
                root.Value,
                fileName.Value);
        }

        return new BoundedRead<T?>(true, null);
    }

    private async Task<bool> IsSeenFromHereAsync(OutputRoot root, string folder, CancellationToken cancellationToken)
    {
        BoundedRead<bool> seen = await reads.ReadAsync(root, () => Directory.Exists(folder), cancellationToken);

        return seen is { Answered: true, Value: true };
    }

    private async Task<BoundedRead<T?>> ReadUnderAsync<T>(
        OutputRoot root,
        RecordingFileName fileName,
        string mounted,
        Func<FileInfo, T> reading,
        CancellationToken cancellationToken)
        where T : struct
    {
        BoundedRead<T?> read = await reads.ReadAsync(
            root,
            () => Look(root, fileName, Path.Combine(mounted, fileName.Value), reading),
            cancellationToken);

        if (!read.Answered)
        {
            logger.LogWarning(
                "The disk under output root {Root} did not say anything of the file {File} within {Seconds} s, so the "
                + "file is read as unanswered rather than as not there, and nothing under that root is read until "
                + "the read that is still out comes back.",
                root.Value,
                fileName.Value,
                BoundedDiskReads.Longest.TotalSeconds);
        }

        return read;
    }

    private T? Look<T>(OutputRoot root, RecordingFileName fileName, string path, Func<FileInfo, T> reading)
        where T : struct
    {
        try
        {
            FileInfo found = new(path);

            return found.Exists ? reading(found) : null;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(
                failure,
                "The file {File} under output root {Root} could not be read off the disk.",
                fileName.Value,
                root.Value);

            return null;
        }
    }
}
