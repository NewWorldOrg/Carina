using System.Threading.Channels;

using Carina.Domain.Streaming;

using Microsoft.Extensions.Logging;

namespace Carina.Infrastructure.Streaming;

internal sealed class LiveHandedOverReading : ILiveHandedOver
{
    internal const int MouthfulsHeldForTheReader = 64;

    internal static readonly TimeSpan LongestTheReaderMayHoldTheFeed = TimeSpan.FromMilliseconds(200);

    private readonly LiveReception reading;

    private readonly LiveSessionSettings settings;

    private readonly TimeProvider clock;

    private readonly ILogger logger;

    private readonly long began;

    private readonly Channel<byte[]> queued;

    private readonly Stream written;

    private readonly LiveSeat seat;

    private long dropped;

    private bool letGo;

    internal LiveHandedOverReading(LiveReception reading, LiveSessionSettings settings, TimeProvider clock, ILogger logger)
    {
        queued = Channel.CreateBounded<byte[]>(
            new BoundedChannelOptions(MouthfulsHeldForTheReader)
            {
                FullMode = BoundedChannelFullMode.DropOldest,
                SingleReader = true,
                SingleWriter = true,
            },
            _ => Interlocked.Increment(ref dropped));

        this.reading = reading;
        this.settings = settings;
        this.clock = clock;
        this.logger = logger;
        began = clock.GetTimestamp();
        written = new Queueing(queued.Writer);
        seat = reading.Take(written, LongestTheReaderMayHoldTheFeed);
        Bytes = new Queued(queued.Reader);
    }

    public Stream Bytes { get; }

    public long ChunksDroppedSinceTheSupplyOpened => Interlocked.Read(ref dropped);

    public async ValueTask<bool> ReachedAsync(CancellationToken cancellationToken)
    {
        using CancellationTokenSource deadline = new(settings.LongestRaise, clock);
        using CancellationTokenSource leash =
            CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, deadline.Token);

        try
        {
            return await queued.Reader.WaitToReadAsync(leash.Token);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return false;
        }
        catch (OperationCanceledException)
        {
            logger.LogWarning(
                "Nothing of the live reception of {Network}:{Service} reached the reader it was handed to within {Seconds} second(s)",
                reading.Network.Value,
                reading.Service.Value,
                settings.LongestRaise.TotalSeconds);

            return false;
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (letGo)
        {
            return;
        }

        letGo = true;

        try
        {
            await reading.Drop(seat);
        }
        finally
        {
            await written.DisposeAsync();
            await Bytes.DisposeAsync();

            reading.Detach();
        }

        logger.LogInformation(
            "The reader handed the live reception of {Network}:{Service} left after {Seconds} second(s), "
            + "having dropped {Dropped} chunk(s)",
            reading.Network.Value,
            reading.Service.Value,
            Math.Round(clock.GetElapsedTime(began).TotalSeconds, 1),
            ChunksDroppedSinceTheSupplyOpened);
    }

    private sealed class Queueing(ChannelWriter<byte[]> into) : Stream
    {
        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush()
        {
        }

        public override Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count)
            => Write(new ReadOnlySpan<byte>(buffer, offset, count));

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            if (buffer.IsEmpty)
            {
                return;
            }

            into.TryWrite(buffer.ToArray());
        }

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            Write(buffer.Span);

            return ValueTask.CompletedTask;
        }

        protected override void Dispose(bool disposing)
        {
            into.TryComplete();

            base.Dispose(disposing);
        }
    }

    private sealed class Queued(ChannelReader<byte[]> from) : Stream
    {
        private byte[] holding = [];

        private int taken;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count)
            => ReadAsync(new Memory<byte>(buffer, offset, count), CancellationToken.None).AsTask().GetAwaiter().GetResult();

        public override async ValueTask<int> ReadAsync(
            Memory<byte> buffer,
            CancellationToken cancellationToken = default)
        {
            if (buffer.IsEmpty)
            {
                return 0;
            }

            while (taken == holding.Length)
            {
                if (from.TryRead(out byte[]? next))
                {
                    holding = next;
                    taken = 0;

                    break;
                }

                if (!await WaitingAsync(cancellationToken))
                {
                    return 0;
                }
            }

            int handed = Math.Min(buffer.Length, holding.Length - taken);

            holding.AsMemory(taken, handed).CopyTo(buffer);
            taken += handed;

            return handed;
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        private async ValueTask<bool> WaitingAsync(CancellationToken cancellationToken)
        {
            try
            {
                return await from.WaitToReadAsync(cancellationToken);
            }
            catch (ChannelClosedException)
            {
                return false;
            }
        }
    }
}
