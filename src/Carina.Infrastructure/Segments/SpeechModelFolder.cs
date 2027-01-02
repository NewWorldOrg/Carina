using System.Collections.Concurrent;
using System.Security.Cryptography;

using Carina.Domain.Segments;

using Microsoft.Extensions.Logging;

namespace Carina.Infrastructure.Segments;

public sealed class SpeechModelFolder(WordsHearingSettings settings, TimeProvider clock, ILogger<SpeechModelFolder> logger)
{
    public const string PartExtension = ".part";

    public static readonly TimeSpan FinishedAfter = TimeSpan.FromMinutes(2);

    private readonly ConcurrentDictionary<string, Looked> looked = new(StringComparer.Ordinal);

    private readonly ConcurrentDictionary<string, bool> undeleted = new(StringComparer.Ordinal);

    public string Path => settings.Models;

    public string PathOf(SpeechModelFile file) => settings.PathOf(file);

    public string PartOf(SpeechModelFile file) => PathOf(file) + PartExtension;

    public SpeechModelFiles StandingOf(SpeechModel model)
    {
        ArgumentNullException.ThrowIfNull(model);

        return model.Files.Min(StandingOf);
    }

    public SpeechModelFiles StandingOf(SpeechModelFile file)
    {
        ArgumentNullException.ThrowIfNull(file);

        if (StampOf(file) is not { } stamp || stamp.Bytes != file.Bytes)
        {
            return SpeechModelFiles.Missing;
        }

        return ContentOf(file, stamp) switch
        {
            null => SpeechModelFiles.Unchecked,
            Content.Right => SpeechModelFiles.Checked,
            _ => SpeechModelFiles.Missing,
        };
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

    public SpeechModelFetched? MakeWayFor(SpeechModel model)
    {
        ArgumentNullException.ThrowIfNull(model);

        return model.Files.Select(MakeWayFor).FirstOrDefault(refused => refused is not null);
    }

    public async Task CheckAsync(SpeechModel model, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(model);

        foreach (SpeechModelFile file in model.Files)
        {
            if (StampOf(file) is { } stamp && ContentOf(file, stamp) is not (Content.Right or Content.Wrong))
            {
                await CheckAsync(model, file, stamp, cancellationToken);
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
            looked[file.Name] = new Looked(stamp, Content.Right);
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

    public bool Delete(SpeechModel model)
    {
        ArgumentNullException.ThrowIfNull(model);

        bool isGone = true;

        foreach (SpeechModelFile file in model.Files.Where(file => File.Exists(PathOf(file))))
        {
            isGone &= TryDelete(file);
        }

        return isGone;
    }

    private bool TryDelete(SpeechModelFile file)
    {
        if (Delete(PathOf(file)) is not null)
        {
            return false;
        }

        looked.TryRemove(file.Name, out _);

        return true;
    }

    private async Task CheckAsync(SpeechModel model, SpeechModelFile file, Stamp stamp, CancellationToken cancellationToken)
    {
        Content content = stamp.Bytes == file.Bytes ? await ReadAsync(model, file, cancellationToken) : Content.Wrong;

        if (content is Content.Wrong && !IsFinished(file, stamp))
        {
            content = Content.Unfinished;
        }

        looked[file.Name] = new Looked(stamp, content);

        if (content is Content.Wrong)
        {
            logger.LogWarning("The file {File} is not the one the model {Model} is made of; it is deleted.", file.Name, model.Id.Value);
            Delete(PathOf(file));
        }
    }

    private async Task<Content> ReadAsync(SpeechModel model, SpeechModelFile file, CancellationToken cancellationToken)
    {
        try
        {
            await using FileStream reading = File.OpenRead(PathOf(file));

            return Convert.ToHexStringLower(await SHA256.HashDataAsync(reading, cancellationToken)) == file.Sha256 ? Content.Right : Content.Wrong;
        }
        catch (FileNotFoundException)
        {
            return Content.Unread;
        }
        catch (Exception refusal) when (refusal is IOException or UnauthorizedAccessException)
        {
            if (looked.GetValueOrDefault(file.Name)?.Content is not Content.Unread)
            {
                logger.LogWarning(refusal, "The file {File} of the model {Model} cannot be read; it is kept, and counts as missing until it can be.", file.Name, model.Id.Value);
            }

            return Content.Unread;
        }
    }

    private bool IsFinished(SpeechModelFile file, Stamp stamp) => clock.GetUtcNow() - stamp.WrittenAt >= FinishedAfter && StampOf(file) == stamp;

    private Content? ContentOf(SpeechModelFile file, Stamp stamp) => looked.TryGetValue(file.Name, out Looked? known) && known.Stamp == stamp ? known.Content : null;

    private SpeechModelFetched? MakeWayFor(SpeechModelFile file)
    {
        if (Directory.Exists(PathOf(file)))
        {
            return new SpeechModelFetched(SpeechModelFailure.NotWritable, $"a folder stands in the place of {file.Name}");
        }

        return StampOf(file) is { } stamp && ContentOf(file, stamp) is Content.Wrong && Delete(PathOf(file)) is { } refusal
            ? new SpeechModelFetched(SpeechModelFailure.NotWritable, $"a wrong file stands in the place of {file.Name} and cannot be deleted", refusal)
            : null;
    }

    private Stamp? StampOf(SpeechModelFile file)
    {
        FileInfo placed = new(PathOf(file));

        return placed.Exists && TargetOf(placed) is { Exists: true } found ? new Stamp(found.Length, found.LastWriteTimeUtc) : null;
    }

    private static FileInfo? TargetOf(FileInfo placed)
    {
        try
        {
            return placed.ResolveLinkTarget(returnFinalTarget: true) as FileInfo ?? placed;
        }
        catch (IOException)
        {
            return null;
        }
    }

    private Exception? Delete(string path)
    {
        try
        {
            File.Delete(path);
            undeleted.TryRemove(path, out _);

            return null;
        }
        catch (Exception refusal) when (refusal is IOException or UnauthorizedAccessException)
        {
            if (undeleted.TryAdd(path, true))
            {
                logger.LogWarning(refusal, "The file {File} of a speech model could not be deleted.", System.IO.Path.GetFileName(path));
            }

            return refusal;
        }
    }

    private sealed record Stamp(long Bytes, DateTime WrittenAt);

    private sealed record Looked(Stamp Stamp, Content Content);

    private enum Content
    {
        Right = 0,

        Wrong = 1,

        Unfinished = 2,

        Unread = 3,
    }
}
