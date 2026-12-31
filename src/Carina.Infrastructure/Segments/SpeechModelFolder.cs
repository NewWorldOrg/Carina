using System.Collections.Concurrent;
using System.Security.Cryptography;

using Carina.Domain.Segments;

using Microsoft.Extensions.Logging;

namespace Carina.Infrastructure.Segments;

public sealed class SpeechModelFolder(WordsHearingSettings settings, ILogger<SpeechModelFolder> logger)
{
    public const string PartExtension = ".part";

    private readonly ConcurrentDictionary<string, Looked> looked = new(StringComparer.Ordinal);

    private readonly ConcurrentDictionary<string, bool> undeleted = new(StringComparer.Ordinal);

    public string Path => settings.Models;

    public string PathOf(SpeechModelFile file)
    {
        ArgumentNullException.ThrowIfNull(file);

        return System.IO.Path.Combine(settings.Models, file.Name);
    }

    public string PartOf(SpeechModelFile file) => PathOf(file) + PartExtension;

    public SpeechModelFiles StandingOf(SpeechModel model)
    {
        ArgumentNullException.ThrowIfNull(model);

        return model.Files.Min(StandingOf);
    }

    public SpeechModelFiles StandingOf(SpeechModelFile file)
    {
        ArgumentNullException.ThrowIfNull(file);

        if (StampOf(file) is not { } stamp)
        {
            return SpeechModelFiles.Missing;
        }

        if (!looked.TryGetValue(file.Name, out Looked? known) || known.Stamp != stamp)
        {
            return SpeechModelFiles.Unchecked;
        }

        return known.IsRight ? SpeechModelFiles.Checked : SpeechModelFiles.Missing;
    }

    public SpeechModelFetched? Make()
    {
        try
        {
            Directory.CreateDirectory(settings.Models);
        }
        catch (Exception refusal) when (refusal is IOException or UnauthorizedAccessException)
        {
            return SpeechModelPart.Refused(refusal);
        }

        return null;
    }

    public async Task CheckAsync(SpeechModel model, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(model);

        foreach (SpeechModelFile file in model.Files.Where(file => StandingOf(file) is SpeechModelFiles.Unchecked))
        {
            if (StampOf(file) is not { } stamp)
            {
                continue;
            }

            bool isRight = stamp.Bytes == file.Bytes && await HoldsAsync(file, cancellationToken);

            looked[file.Name] = new Looked(stamp, isRight);

            if (!isRight)
            {
                logger.LogWarning("The file {File} is not the one the model {Model} is made of; it is deleted and downloaded again.", file.Name, model.Id.Value);
                Delete(PathOf(file));
            }
        }
    }

    public SpeechModelFetched Put(SpeechModelFile file)
    {
        try
        {
            File.Move(PartOf(file), PathOf(file), overwrite: true);
        }
        catch (Exception refusal) when (refusal is IOException or UnauthorizedAccessException)
        {
            return SpeechModelPart.Refused(refusal);
        }

        if (StampOf(file) is { } stamp)
        {
            looked[file.Name] = new Looked(stamp, true);
        }

        return SpeechModelFetched.Whole;
    }

    public void DropPart(SpeechModelFile file)
    {
        if (File.Exists(PartOf(file)))
        {
            Delete(PartOf(file));
        }
    }

    public void Delete(SpeechModel model)
    {
        ArgumentNullException.ThrowIfNull(model);

        foreach (SpeechModelFile file in model.Files.Where(file => File.Exists(PathOf(file))))
        {
            looked.TryRemove(file.Name, out _);
            Delete(PathOf(file));
        }
    }

    private async Task<bool> HoldsAsync(SpeechModelFile file, CancellationToken cancellationToken)
    {
        try
        {
            await using FileStream reading = File.OpenRead(PathOf(file));

            return Convert.ToHexStringLower(await SHA256.HashDataAsync(reading, cancellationToken)) == file.Sha256;
        }
        catch (Exception unread) when (unread is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private Stamp? StampOf(SpeechModelFile file)
    {
        FileInfo found = new(PathOf(file));

        return found.Exists ? new Stamp(found.Length, found.LastWriteTimeUtc) : null;
    }

    private void Delete(string path)
    {
        try
        {
            File.Delete(path);
            undeleted.TryRemove(path, out _);
        }
        catch (Exception refusal) when (refusal is IOException or UnauthorizedAccessException)
        {
            if (undeleted.TryAdd(path, true))
            {
                logger.LogWarning(refusal, "The file {File} of a speech model could not be deleted.", System.IO.Path.GetFileName(path));
            }
        }
    }

    private sealed record Stamp(long Bytes, DateTime WrittenAt);

    private sealed record Looked(Stamp Stamp, bool IsRight);
}
