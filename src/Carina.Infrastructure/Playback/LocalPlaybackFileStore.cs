using Carina.Domain.Encodings;
using Carina.Domain.Playback;
using Carina.Domain.Recordings;
using Carina.Domain.Streaming;

using Microsoft.Extensions.Logging;

namespace Carina.Infrastructure.Playback;

public sealed class LocalPlaybackFileStore(
    IOutputRootMounts mounts,
    EncodeSettings encodes,
    ILogger<LocalPlaybackFileStore> logger) : IPlaybackFileStore
{
    public PlaybackFileSearch Find(OutputRoot root, RecordingFileName fileName)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(fileName);

        return Where(root, fileName) is { } path
            ? LookAt(root, fileName, path)
            : PlaybackFileSearch.Missing(PlaybackFileAbsence.OutOfReach);
    }

    public async Task<PlaybackFileSearch> FindAsync(
        OutputRoot root,
        RecordingFileName fileName,
        CancellationToken cancellationToken)
    {
        PlaybackFileSearch first = Find(root, fileName);

        if (first.Found is not null || (mounts.WhereIs(root) is null && ForArtefacts(root) is not null))
        {
            return first;
        }

        OutputRootSecondLook look = await mounts.LookAgainAsync(root, cancellationToken);

        return look.Standing switch
        {
            SecondLookStanding.NotAsked => first,
            SecondLookStanding.Seen when Under(look.Path!, root, fileName) is { } path => LookAt(root, fileName, path),
            _ => PlaybackFileSearch.Missing(PlaybackFileAbsence.OutOfReach),
        };
    }

    public PlaybackFileOpening OpenRead(PlaybackFile file)
    {
        ArgumentNullException.ThrowIfNull(file);

        if (Where(file.Root, file.Name) is not { } path)
        {
            return PlaybackFileOpening.Missing(PlaybackFileAbsence.OutOfReach);
        }

        try
        {
            return PlaybackFileOpening.Of(File.OpenRead(path));
        }
        catch (FileNotFoundException)
        {
            return PlaybackFileOpening.Missing(PlaybackFileAbsence.Gone);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(
                failure,
                "The file {File} under output root {Root} could not be opened to be read.",
                file.Name.Value,
                file.Root.Value);

            return PlaybackFileOpening.Missing(PlaybackFileAbsence.OutOfReach);
        }
    }

    public StreamSource? SourceOf(PlaybackFile file)
    {
        ArgumentNullException.ThrowIfNull(file);

        return Where(file.Root, file.Name) is { } path ? new StreamSource(path) : null;
    }

    private PlaybackFileSearch LookAt(OutputRoot root, RecordingFileName fileName, string path)
    {
        try
        {
            var found = new FileInfo(path);

            if (found.Exists)
            {
                return PlaybackFileSearch.Of(new PlaybackFile(root, fileName, found.Length));
            }

            return PlaybackFileSearch.Missing(
                Directory.Exists(Path.GetDirectoryName(path))
                    ? PlaybackFileAbsence.Gone
                    : PlaybackFileAbsence.OutOfReach);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(
                failure,
                "The file {File} under output root {Root} could not be looked at.",
                fileName.Value,
                root.Value);

            return PlaybackFileSearch.Missing(PlaybackFileAbsence.OutOfReach);
        }
    }

    private string? ForArtefacts(OutputRoot root)
        => encodes.OutputRoots.FirstOrDefault(candidate => candidate.Root.Equals(root))?.Path;

    private string? Where(OutputRoot root, RecordingFileName fileName)
    {
        string? mounted = mounts.WhereIs(root) ?? ForArtefacts(root);

        if (mounted is null)
        {
            logger.LogWarning(
                "Output root {Root} is named by the ledger and nothing tells this process where it is mounted, "
                + "so the file {File} under it cannot be played.",
                root.Value,
                fileName.Value);

            return null;
        }

        return Under(mounted, root, fileName);
    }

    private string? Under(string mounted, OutputRoot root, RecordingFileName fileName)
    {
        string path = Path.Combine(mounted, fileName.Value);

        if (RecordingFilePlace.LiesDirectlyUnder(mounted, path))
        {
            return path;
        }

        logger.LogWarning(
            "The file {File} does not lie directly under output root {Root}, so it is not played.",
            fileName.Value,
            root.Value);

        return null;
    }
}
