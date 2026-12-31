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

        string? mounted = mounts.WhereIs(root) ?? (await mounts.LookAgainAsync(root, cancellationToken)).Path;

        if (mounted is null)
        {
            logger.LogWarning(
                "Output root {Root} is named by the ledger and nothing tells this process where it is mounted, "
                + "so the file {File} under it cannot be read.",
                root.Value,
                fileName.Value);

            return new BoundedRead<T?>(true, null);
        }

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
