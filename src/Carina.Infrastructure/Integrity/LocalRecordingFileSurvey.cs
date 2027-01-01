using Carina.Domain.Integrity;
using Carina.Domain.Recordings;

using Microsoft.Extensions.Logging;

namespace Carina.Infrastructure.Integrity;

public sealed class LocalRecordingFileSurvey(
    IOutputRootMounts mounts,
    ILogger<LocalRecordingFileSurvey> logger) : IRecordingFileSurvey
{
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

        return Walked(root, mounted, cancellationToken);
    }

    private RootListing Walked(OutputRoot root, string path, CancellationToken cancellationToken)
        => Walk(root, path, StoragePlace.Recordings, logger, cancellationToken);

    public static RootListing Walk(
        OutputRoot root,
        string path,
        StoragePlace place,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(logger);

        try
        {
            if (!Directory.Exists(path))
            {
                logger.LogWarning(
                    "{Place} {Root} is configured at {Path}, and there is no directory there.",
                    place,
                    root.Value,
                    path);

                return RootListing.OutOfReach(root, place);
            }

            List<StoredFile> files = [];

            foreach (string entry in Directory.EnumerateFiles(path, "*", HowItWalks))
            {
                cancellationToken.ThrowIfCancellationRequested();

                FileInfo found = new(entry);

                if (found.Exists)
                {
                    files.Add(new StoredFile(Under(path, entry), found.Length, found.LastWriteTimeUtc));
                }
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
}
