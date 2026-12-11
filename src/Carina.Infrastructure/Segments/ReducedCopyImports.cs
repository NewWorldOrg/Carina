using Carina.Domain.Segments;

using Microsoft.Extensions.Logging;

namespace Carina.Infrastructure.Segments;

public sealed class ReducedCopyImports(
    LearningImportSettings settings,
    IReducedCopyImporter importer,
    LearningRecords records,
    TimeProvider clock,
    ILogger<ReducedCopyImports> logger,
    Func<string, ReducedCopyRead>? reader = null)
{
    private static readonly ExtractionVersion Reduced = ExtractionVersion.CurrentFromReducedCopy;

    private readonly Lock gate = new();

    private readonly HashSet<string> lookedAt = new(StringComparer.Ordinal);

    private int imported;

    private int notImported;

    private bool toldSince = true;

    private bool unlisted;

    public async Task<ReducedCopy?> ClaimNextAsync(CancellationToken cancellationToken)
    {
        if (settings.ImportFrom is not { } shelf || Listed(shelf) is not { } directories)
        {
            return null;
        }

        foreach (string directory in directories.Where(Unseen))
        {
            if (Readable(directory) is not { } copy)
            {
                continue;
            }

            switch (await ClaimAsync(copy, cancellationToken))
            {
                case ExtractionChange.Written:
                    return copy;
                case ExtractionChange.AnotherIsReading:
                    return null;
                case ExtractionChange.KeptMoving:
                    continue;
                default:
                    Seen(directory);
                    continue;
            }
        }

        TellOnce(shelf);

        return null;
    }

    public async Task ImportAsync(ReducedCopy copy, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(copy);

        await importer.ImportAsync(copy, cancellationToken);

        LearningExtraction? record = await records.FindAsync(copy.Id, cancellationToken);
        bool kept = record is { State: LearningExtractionState.Done or LearningExtractionState.Partial } && Equals(record.Version, Reduced);

        lock (gate)
        {
            lookedAt.Add(copy.Directory);
            imported += kept ? 1 : 0;
            notImported += kept ? 0 : 1;
            toldSince = false;
        }
    }

    private ReducedCopy? Readable(string directory)
    {
        ReducedCopyRead read;

        try
        {
            read = (reader ?? ReducedCopyReader.Read)(directory);
        }
        catch (Exception unexpected) when (unexpected is not OperationCanceledException)
        {
            NotImported(directory);
            logger.LogError(
                unexpected,
                "Reading the reduced copy in {Directory} broke off, so it is not imported; it is not looked at again until the app starts again.",
                directory);

            return null;
        }

        if (read.Copy is null)
        {
            NotImported(directory);
            logger.LogWarning(read.Cause, "The reduced copy in {Directory} is not imported: {Reason}", directory, read.Refusal);
        }

        return read.Copy;
    }

    private async Task<ExtractionChange> ClaimAsync(ReducedCopy copy, CancellationToken cancellationToken)
    {
        if (await records.FindAsync(copy.Id, cancellationToken) is null)
        {
            await records.AddAsync(LearningExtraction.Waiting(copy.Id, copy.Programme, Now()), cancellationToken);
        }

        return await records.ChangeAsync(
            copy.Id,
            record =>
            {
                if (!record.AwaitsImport(Reduced))
                {
                    return false;
                }

                record.Import(Reduced, Now());

                return true;
            },
            cancellationToken);
    }

    private IReadOnlyList<string>? Listed(string shelf)
    {
        try
        {
            IReadOnlyList<string> directories =
            [
                .. Directory.EnumerateDirectories(shelf)
                    .Where(directory => !Path.GetFileName(directory).StartsWith('.'))
                    .Order(StringComparer.Ordinal),
            ];

            if (unlisted)
            {
                unlisted = false;
                logger.LogInformation("The reduced copies under {Shelf} can be listed again; they are looked for and imported from now on.", shelf);
            }

            return directories;
        }
        catch (Exception unreadable) when (unreadable is IOException or UnauthorizedAccessException)
        {
            if (!unlisted)
            {
                unlisted = true;
                logger.LogWarning(
                    unreadable,
                    "The reduced copies under {Shelf} cannot be listed, so none is imported; they are looked for again at every look: {Reason}",
                    shelf,
                    unreadable.Message);
            }

            return null;
        }
    }

    private bool Unseen(string directory)
    {
        lock (gate)
        {
            return !lookedAt.Contains(directory);
        }
    }

    private void Seen(string directory)
    {
        lock (gate)
        {
            lookedAt.Add(directory);
        }
    }

    private void NotImported(string directory)
    {
        lock (gate)
        {
            lookedAt.Add(directory);
            notImported++;
            toldSince = false;
        }
    }

    private void TellOnce(string shelf)
    {
        int done;
        int left;

        lock (gate)
        {
            if (toldSince)
            {
                return;
            }

            toldSince = true;
            done = imported;
            left = notImported;
        }

        logger.LogInformation(
            "Every reduced copy under {Shelf} has been looked at: {Imported} imported since the start, {NotImported} not imported.",
            shelf,
            done,
            left);
    }

    private DateTime Now() => clock.GetUtcNow().UtcDateTime;
}
