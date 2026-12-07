using Carina.Domain.Captions;
using Carina.Domain.DataBroadcast;
using Carina.Domain.Recordings;
using Carina.Infrastructure.Captions;
using Carina.Infrastructure.Logs;

using Microsoft.Extensions.Logging;

namespace Carina.Infrastructure.DataBroadcast;

public sealed class DataBroadcastShelf(CaptionSettings settings, ILogger<DataBroadcastShelf> logger) : IDataBroadcastRecords
{
    public const string Extension = ".databroadcast";

    private const string HeadTrouble = "data-broadcast-record-head";

    private readonly TroublesAlreadyTold told = new();

    public bool KeepsAnything => settings.WrittenTo is not null;

    public async Task KeepAsync(RecordingId id, DataBroadcastRecord record, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(record);

        string kept = Kept(id);
        string unfinished = kept + CaptionShelf.Unfinished;

        Directory.CreateDirectory(settings.WrittenTo!);

        try
        {
            await using (FileStream writing = File.Create(unfinished, 1 << 16, FileOptions.Asynchronous))
            {
                DataBroadcastRecordFormat.Write(record, writing);
                await writing.FlushAsync(cancellationToken);
                writing.Flush(flushToDisk: true);
            }

            File.Move(unfinished, kept, overwrite: true);
        }
        catch
        {
            Unlink(unfinished);

            throw;
        }
    }

    public async Task<DataBroadcastRecord?> ReadAsync(RecordingId id, CancellationToken cancellationToken)
    {
        if (PathOf(id) is not { } kept || !File.Exists(kept))
        {
            return null;
        }

        ArgumentException? refused = null;

        try
        {
            DataBroadcastRecord? record = DataBroadcastRecordFormat.Read(
                await File.ReadAllBytesAsync(kept, cancellationToken),
                caught => refused = caught);

            if (record is null)
            {
                NotARecord(id, refused);
            }

            return record;
        }
        catch (FileNotFoundException)
        {
            return null;
        }
    }

    public long? BytesOf(RecordingId id)
    {
        if (PathOf(id) is not { } kept)
        {
            return null;
        }

        FileInfo file = new(kept);

        return file.Exists ? file.Length : null;
    }

    public async Task<DataBroadcastOutline?> OutlineAsync(RecordingId id, CancellationToken cancellationToken)
    {
        ArgumentException? refused = null;
        Looked<DataBroadcastOutline> outline = await WithKeptAsync(
            id,
            reading => DataBroadcastRecordFormat.OutlineAsync(reading, cancellationToken, caught => refused = caught));

        if (outline is { WasThere: true, Read: null })
        {
            NotARecord(id, refused);
        }

        return outline.Read;
    }

    public async Task<ModuleVersion?> ModuleAsync(RecordingId id, ModuleVersionKey key, CancellationToken cancellationToken)
    {
        ArgumentException? refused = null;
        Looked<ModuleVersion> module = await WithKeptAsync(
            id,
            reading => DataBroadcastRecordFormat.FindAsync(reading, key, cancellationToken, caught => refused = caught));

        if (refused is not null)
        {
            logger.LogWarning(
                refused,
                "A module in the record kept of the data broadcast of recording {Recording} holds a value that cannot be "
                + "read, so it is answered as not there.",
                id.Wire);
        }

        return module.Read;
    }

    public bool Holds(RecordingId id) => PathOf(id) is { } kept && HeadsARecord(id, kept);

    public void Forget(RecordingId id)
    {
        Unlink(Kept(id));
        told.Cleared(HeadTrouble, id.Value);
    }

    public string? PathOf(RecordingId id)
    {
        ArgumentNullException.ThrowIfNull(id);

        return settings.WrittenTo is { } shelf ? Path.Combine(shelf, id.Wire + Extension) : null;
    }

    private void NotARecord(RecordingId id, ArgumentException? refused)
        => logger.LogWarning(
            refused,
            "The record kept of the data broadcast of recording {Recording} cannot be read as one, so it is answered as "
            + "not there.",
            id.Wire);

    private async Task<Looked<T>> WithKeptAsync<T>(RecordingId id, Func<FileStream, Task<T?>> read)
        where T : class
    {
        if (PathOf(id) is not { } kept || !File.Exists(kept))
        {
            return new Looked<T>(false, null);
        }

        try
        {
            await using FileStream reading = File.OpenRead(kept);

            return new Looked<T>(true, await read(reading));
        }
        catch (FileNotFoundException)
        {
            return new Looked<T>(false, null);
        }
    }

    private bool HeadsARecord(RecordingId id, string kept)
    {
        byte[] head = new byte[DataBroadcastRecordFormat.HeaderLength];

        try
        {
            using FileStream reading = File.OpenRead(kept);
            int read = reading.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);

            told.Cleared(HeadTrouble, id.Value);

            return DataBroadcastRecordFormat.Heads(head.AsSpan(0, read));
        }
        catch (Exception missing) when (missing is FileNotFoundException or DirectoryNotFoundException)
        {
            told.Cleared(HeadTrouble, id.Value);

            return false;
        }
        catch (Exception unreadable) when (unreadable is IOException or UnauthorizedAccessException)
        {
            logger.Log(
                told.IsNews(HeadTrouble, id.Value, unreadable.GetType().Name) ? LogLevel.Warning : LogLevel.Debug,
                unreadable,
                "The record kept of the data broadcast of recording {Recording} could not be read, so it is answered as "
                + "not there.",
                id.Wire);

            return false;
        }
    }

    private static void Unlink(string path)
    {
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }

    private string Kept(RecordingId id)
        => PathOf(id) ?? throw new InvalidOperationException("No directory is configured for the records taken from recordings.");

    private readonly record struct Looked<T>(bool WasThere, T? Read)
        where T : class;
}
