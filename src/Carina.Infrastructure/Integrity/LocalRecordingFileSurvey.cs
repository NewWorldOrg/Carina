using Carina.Domain.Integrity;
using Carina.Domain.Recordings;
using Carina.Infrastructure.Recordings;

using Microsoft.Extensions.Logging;

namespace Carina.Infrastructure.Integrity;

public sealed class LocalRecordingFileSurvey(
    IOutputRootMounts mounts,
    BoundedDiskReads reads,
    ILogger<LocalRecordingFileSurvey> logger) : IRecordingFileSurvey
{
    public const int FilesReadAtOnce = 200;

    public static readonly EnumerationOptions HowItWalks = new()
    {
        RecurseSubdirectories = true,
        IgnoreInaccessible = false,
        AttributesToSkip = FileAttributes.ReparsePoint,
    };

    public Task<IReadOnlyList<OutputRoot>> RootsAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        IReadOnlyList<OutputRoot> roots = [.. mounts.All().Select(mounted => mounted.Root)];

        return Task.FromResult(roots);
    }

    public async Task<RootListing> ListAsync(OutputRoot root, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(root);
        cancellationToken.ThrowIfCancellationRequested();

        OutputRootSecondLook look = await mounts.LookAgainAsync(root, cancellationToken);

        if (look.Standing is SecondLookStanding.Unanswered or SecondLookStanding.Unseen)
        {
            logger.LogWarning(
                "Output root {Root} is a disk the driver was asked about again and {Answer}, so nothing under "
                + "the folder last held for it is read and no row that names it is judged.",
                root.Value,
                look.Standing is SecondLookStanding.Unseen ? "does not name among the disks it sees" : "gave no answer for");

            return RootListing.OutOfReach(root);
        }

        if (look.Path is not { } mounted)
        {
            logger.LogWarning(
                "Output root {Root} is named by the ledger but nothing tells this process where it is mounted.",
                root.Value);

            return RootListing.OutOfReach(root);
        }

        return await WalkAsync(root, mounted, StoragePlace.Recordings, reads, logger, cancellationToken);
    }

    public static async Task<RootListing> WalkAsync(
        OutputRoot root,
        string path,
        StoragePlace place,
        BoundedDiskReads reads,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(reads);
        ArgumentNullException.ThrowIfNull(logger);

        try
        {
            DirectoryWalk walk = new(path);
            List<StoredFile> files = [];
            BoundedRead<FilesRead> read;

            do
            {
                read = await reads.ReadAsync(root, walk.Next, cancellationToken);
                files.AddRange(read.Value?.Files ?? []);
            }
            while (read is { Answered: true, Value.Standing: WalkStanding.MoreToCome });

            if (!read.Answered)
            {
                logger.LogWarning(
                    "{Place} {Root} at {Path} did not answer in time, so nothing under it is judged this time.",
                    place,
                    root.Value,
                    path);

                return RootListing.OutOfReach(root, place);
            }

            if (read.Value?.Standing is WalkStanding.NoDirectory)
            {
                logger.LogWarning(
                    "{Place} {Root} is configured at {Path}, and there is no directory there.",
                    place,
                    root.Value,
                    path);

                return RootListing.OutOfReach(root, place);
            }

            return RootListing.Of(root, files, place);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(
                failure,
                "{Place} {Root} at {Path} could not be read, so nothing under it is judged this time.",
                place,
                root.Value,
                path);

            return RootListing.OutOfReach(root, place);
        }
    }

    private static string Under(string root, string entry)
        => Path.GetRelativePath(root, entry).Replace(Path.DirectorySeparatorChar, '/');

    private enum WalkStanding
    {
        MoreToCome = 1,

        Ended = 2,

        NoDirectory = 3,
    }

    private sealed record FilesRead(IReadOnlyList<StoredFile> Files, WalkStanding Standing);

    private sealed class DirectoryWalk(string path)
    {
        private IEnumerator<string>? entries;

        public FilesRead Next()
        {
            if (entries is null && !Directory.Exists(path))
            {
                return new FilesRead([], WalkStanding.NoDirectory);
            }

            entries ??= Directory.EnumerateFiles(path, "*", HowItWalks).GetEnumerator();

            try
            {
                FilesRead read = Read(entries);

                if (read.Standing is WalkStanding.Ended)
                {
                    entries.Dispose();
                }

                return read;
            }
            catch
            {
                entries.Dispose();

                throw;
            }
        }

        private FilesRead Read(IEnumerator<string> held)
        {
            List<StoredFile> files = [];

            for (int looked = 0; looked < FilesReadAtOnce; looked++)
            {
                if (!held.MoveNext())
                {
                    return new FilesRead(files, WalkStanding.Ended);
                }

                FileInfo found = new(held.Current);

                if (found.Exists)
                {
                    files.Add(new StoredFile(Under(path, held.Current), found.Length, found.LastWriteTimeUtc));
                }
            }

            return new FilesRead(files, WalkStanding.MoreToCome);
        }
    }
}
