using System.Security.Cryptography;

using Carina.Domain.Segments;

namespace Carina.Infrastructure.Segments;

public sealed record SpeechModelFetched(SpeechModelFailure? Failure, string? Reason = null, Exception? Cause = null, long? Short = null)
{
    public static readonly SpeechModelFetched Whole = new(Failure: null);
}

internal sealed class SpeechModelPart(string path) : IAsyncDisposable
{
    private const int NoSpaceLeft = 28;

    private const int QuotaReached = 122;

    private static readonly FileStreamOptions Writing = new()
    {
        Mode = FileMode.Create,
        Access = FileAccess.Write,
        Share = FileShare.Read,
        BufferSize = 0,
        Options = FileOptions.Asynchronous,
    };

    private readonly IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

    private FileStream? stream;

    public long Written { get; private set; }

    public static SpeechModelFetched Refused(Exception refusal)
    {
        ArgumentNullException.ThrowIfNull(refusal);

        return refusal.HResult is NoSpaceLeft or QuotaReached
            ? new SpeechModelFetched(SpeechModelFailure.NoSpace, "the disk is full", refusal)
            : new SpeechModelFetched(SpeechModelFailure.NotWritable, "the folder cannot be written", refusal);
    }

    public SpeechModelFetched? Open()
    {
        try
        {
            stream = File.Open(path, Writing);
        }
        catch (Exception refusal) when (refusal is IOException or UnauthorizedAccessException)
        {
            return Refused(refusal);
        }

        return null;
    }

    public async Task<SpeechModelFetched?> AppendAsync(ReadOnlyMemory<byte> bytes, CancellationToken cancellationToken)
    {
        try
        {
            await stream!.WriteAsync(bytes, cancellationToken);
        }
        catch (Exception refusal) when (refusal is IOException or UnauthorizedAccessException)
        {
            return Refused(refusal);
        }

        hash.AppendData(bytes.Span);
        Written += bytes.Length;

        return null;
    }

    public SpeechModelFetched Finish(SpeechModelFile file)
    {
        ArgumentNullException.ThrowIfNull(file);

        if (Written != file.Bytes)
        {
            return new SpeechModelFetched(SpeechModelFailure.Damaged, $"{Written} byte(s) came instead of {file.Bytes}");
        }

        if (Convert.ToHexStringLower(hash.GetHashAndReset()) != file.Sha256)
        {
            return new SpeechModelFetched(SpeechModelFailure.Damaged, "its SHA-256 is not the one published");
        }

        try
        {
            stream!.Flush(flushToDisk: true);
        }
        catch (IOException refusal)
        {
            return Refused(refusal);
        }

        return SpeechModelFetched.Whole;
    }

    public async ValueTask DisposeAsync()
    {
        hash.Dispose();

        if (stream is not null)
        {
            await stream.DisposeAsync();
        }
    }
}
