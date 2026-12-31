namespace Carina.TestSupport;

public sealed class PacedStream : Stream
{
    private static readonly TimeSpan Deadlock = TimeSpan.FromSeconds(30);

    private readonly byte[] bytes;
    private readonly int chunkSize;
    private readonly bool gated;
    private readonly SemaphoreSlim allowed = new(0);
    private readonly SemaphoreSlim parked = new(0);

    private readonly Exception? torn;

    private int at;
    private int reads;
    private int seen;

    private PacedStream(byte[] bytes, int chunkSize, bool gated, Exception? torn = null)
    {
        this.bytes = bytes;
        this.chunkSize = chunkSize;
        this.gated = gated;
        this.torn = torn;
    }

    public static PacedStream Ungated(byte[] bytes) => new(bytes, bytes.Length, gated: false);

    public static PacedStream InChunksOf(byte[] bytes, int chunkSize) => new(bytes, chunkSize, gated: true);

    public static PacedStream Sliced(byte[] bytes, int chunkSize) => new(bytes, chunkSize, gated: false);

    public static PacedStream Torn()
        => FallingOverWith(new IOException("The driver tore the stream down before its end."));

    public static PacedStream FallingOverWith(Exception failure) => new([], 0, gated: false, torn: failure);

    public int Reads => Volatile.Read(ref reads);

    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => false;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public bool Allow(int chunks)
    {
        try
        {
            allowed.Release(chunks);

            return true;
        }
        catch (ObjectDisposedException)
        {
            return false;
        }
    }

    public void AwaitParkedBefore(int read)
    {
        while (seen < read)
        {
            if (!parked.Wait(Deadlock))
            {
                throw new TimeoutException(
                    $"The scan never settled before read {seen + 1}; it is stuck somewhere else.");
            }

            seen++;
        }
    }

    public override async ValueTask<int> ReadAsync(
        Memory<byte> buffer,
        CancellationToken cancellationToken = default)
    {
        if (gated)
        {
            parked.Release();
            await allowed.WaitAsync(cancellationToken);
        }

        if (torn is not null)
        {
            throw torn;
        }

        Interlocked.Increment(ref reads);

        int take = Math.Min(Math.Min(chunkSize, buffer.Length), bytes.Length - at);

        if (take <= 0)
        {
            return 0;
        }

        bytes.AsMemory(at, take).CopyTo(buffer);
        at += take;

        return take;
    }

    public override Task<int> ReadAsync(
        byte[] buffer,
        int offset,
        int count,
        CancellationToken cancellationToken)
        => ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override int Read(byte[] buffer, int offset, int count)
        => ReadAsync(buffer, offset, count, CancellationToken.None).GetAwaiter().GetResult();

    public override void Flush()
    {
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            allowed.Dispose();
            parked.Dispose();
        }

        base.Dispose(disposing);
    }
}
