using Carina.Api.Events;
using Carina.Api.Tests.Support;
using Carina.Infrastructure.Events;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

using Puppis.Contracts;

namespace Carina.Api.Tests.Unit.App.Events;

internal sealed class Sink : Stream
{
    private readonly Lock gate = new();

    private readonly List<byte> written = [];

    public override bool CanRead => false;

    public override bool CanSeek => false;

    public override bool CanWrite => true;

    public override long Length => Text().Length;

    public override long Position
    {
        get => Length;
        set => throw new NotSupportedException();
    }

    public override void Flush()
    {
    }

    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count)
    {
        ArgumentNullException.ThrowIfNull(buffer);

        lock (gate)
        {
            written.AddRange(buffer.AsSpan(offset, count));
        }
    }

    public string Text()
    {
        lock (gate)
        {
            return System.Text.Encoding.UTF8.GetString([.. written]);
        }
    }
}

[Trait("Category", "Unit")]
public sealed class AppEventStreamTests
{
    private static readonly TimeSpan Quickly = TimeSpan.FromMilliseconds(20);

    private static readonly TimeSpan LongEnough = TimeSpan.FromSeconds(5);

    private readonly RecordedStartup said = new();

    [Fact]
    public void ASignalFrameCarriesABareDataLineSoAnEventSourceDispatchesItWithoutAPayload()
    {
        Assert.Equal("event: tuners\ndata\n\n", AppEventStream.Frame(AppEvents.Tuners));
    }

    [Fact]
    public void TheKeepaliveIsACommentSoAnEventSourceDispatchesNothingForIt()
    {
        Assert.StartsWith(":", AppEventStream.Keepalive, StringComparison.Ordinal);
        Assert.EndsWith("\n\n", AppEventStream.Keepalive, StringComparison.Ordinal);
        Assert.DoesNotContain("event:", AppEventStream.Keepalive, StringComparison.Ordinal);
        Assert.DoesNotContain("data", AppEventStream.Keepalive, StringComparison.Ordinal);
    }

    [Fact]
    public void TheKeepaliveGoesOutOftenEnoughToOutlastAnIdleProxyInFront()
    {
        Assert.True(AppEventStream.BetweenKeepalives < TimeSpan.FromSeconds(30));
        Assert.True(AppEventStream.BetweenKeepalives > TimeSpan.Zero);
    }

    [Fact]
    public async Task AStreamThatCarriesNoSignalStillWritesSoThatWhateverIsInFrontSeesTraffic()
    {
        var hub = new AppEventHub();
        var sink = new Sink();
        HttpContext context = Streaming(sink, out CancellationTokenSource stop);

        Task carrying = AppEventStream.Invoke(context, hub, Record(), LongEnough, Quickly);

        await Until(() => sink.Text().Contains(AppEventStream.Keepalive, StringComparison.Ordinal));

        await stop.CancelAsync();
        await carrying;
        stop.Dispose();

        Assert.Contains(AppEventStream.Keepalive, sink.Text(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ASignalStillArrivesOnAStreamThatHasBeenKeepingItselfAlive()
    {
        var hub = new AppEventHub();
        var sink = new Sink();
        HttpContext context = Streaming(sink, out CancellationTokenSource stop);

        Task carrying = AppEventStream.Invoke(context, hub, Record(), LongEnough, Quickly);

        await Until(() => sink.Text().Contains(AppEventStream.Keepalive, StringComparison.Ordinal));

        hub.Signal(AppEventName.Tuners);

        await Until(() => sink.Text().Contains("event: tuners", StringComparison.Ordinal));

        await stop.CancelAsync();
        await carrying;
        stop.Dispose();
    }

    private EventStreamRecord Record() => new(said.For<EventStreamRecord>());

    [Fact]
    public async Task ListenersTurnedAwayBecauseEveryPlaceIsTakenLeaveOneWarningAndNotOneEach()
    {
        var hub = new AppEventHub(1);
        EventStreamRecord record = Record();
        HttpContext one = Streaming(new MemoryStream(), out CancellationTokenSource stopOne);
        HttpContext another = Streaming(new MemoryStream(), out CancellationTokenSource stopAnother);

        Assert.True(hub.TryListen(out AppEventListener? held));

        await AppEventStream.Invoke(one, hub, record, LongEnough, Quickly);
        await AppEventStream.Invoke(another, hub, record, LongEnough, Quickly);

        held.Dispose();
        stopOne.Dispose();
        stopAnother.Dispose();

        Assert.Equal(StatusCodes.Status429TooManyRequests, another.Response.StatusCode);

        SaidLine told = Assert.Single(said.Everything);

        Assert.Equal(LogLevel.Warning, told.Level);
        Assert.Equal("1", told.Only("Limit"));
    }

    [Fact]
    public async Task AListenerSeatedAfterOthersWereTurnedAwayLeavesOneLineSayingHowMany()
    {
        var hub = new AppEventHub(1);
        EventStreamRecord record = Record();
        HttpContext refused = Streaming(new MemoryStream(), out CancellationTokenSource stopRefused);
        var sink = new Sink();
        HttpContext seated = Streaming(sink, out CancellationTokenSource stop);

        Assert.True(hub.TryListen(out AppEventListener? held));

        await AppEventStream.Invoke(refused, hub, record, LongEnough, Quickly);

        held.Dispose();

        Task carrying = AppEventStream.Invoke(seated, hub, record, LongEnough, Quickly);

        await Until(() => sink.Text().Contains(AppEventStream.Keepalive, StringComparison.Ordinal));
        await stop.CancelAsync();
        await carrying;
        stop.Dispose();
        stopRefused.Dispose();

        Assert.Equal([LogLevel.Warning, LogLevel.Information], said.Everything.Select(line => line.Level));
        Assert.Equal("1", said.Everything[1].Only("TurnedAway"));
    }

    [Fact]
    public async Task AListenerTurnedAwayBecauseTheAppIsShuttingDownLeavesNoWarning()
    {
        var hub = new AppEventHub(1);
        HttpContext context = Streaming(new MemoryStream(), out CancellationTokenSource stop);

        hub.CloseAll();

        await AppEventStream.Invoke(context, hub, Record(), LongEnough, Quickly);

        stop.Dispose();

        Assert.Equal(StatusCodes.Status503ServiceUnavailable, context.Response.StatusCode);
        Assert.Empty(said.Everything);
    }

    private static HttpContext Streaming(Stream body, out CancellationTokenSource stop)
    {
        stop = new CancellationTokenSource();

        var context = new DefaultHttpContext();
        context.Response.Body = body;
        context.RequestAborted = stop.Token;

        return context;
    }

    private static async Task Until(Func<bool> settled)
    {
        for (int tries = 0; tries < 200; tries++)
        {
            if (settled())
            {
                return;
            }

            await Task.Delay(25);
        }

        Assert.Fail("The stream never wrote what was expected of it.");
    }
}
