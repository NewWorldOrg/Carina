using System.Net.WebSockets;

using Carina.Api.Live;
using Carina.Api.Tests.Support;
using Carina.Domain.Streaming;
using Carina.Infrastructure.Streaming;
using Carina.TestSupport;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Carina.Api.Tests.Unit.App.Streaming;

[Trait("Category", "Unit")]
public sealed class LiveWireTests
{
    private static readonly DateTimeOffset Opened = new(2026, 9, 13, 4, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task ASocketThatIsAlreadyGoneWhenItIsListenedToEndsAsTheViewerLeaving()
    {
        var socket = new ScriptedWebSocket { ReceiveThrows = new ObjectDisposedException(nameof(WebSocket)) };
        LiveDepartureLedger ledger = Ledger();

        await LiveWire.Invoke(Asking(socket), new SeatingAt(new HeldLiveSource()), new HeldSoundOnAir(), ledger, Impatient(), Running, Clock, new AlreadyChosen(LiveEncoder.Software), Wires());

        Assert.Equal(1L, Counted(ledger, LiveDeparture.ViewerLeft).Times);
    }

    [Fact]
    public async Task AWireWhoseCarryingThrewIsStillWrittenDownAsHavingEnded()
    {
        var socket = new ScriptedWebSocket { ReceiveThrows = new NotSupportedException("nothing here knows this one") };
        LiveDepartureLedger ledger = Ledger();

        await LiveWire.Invoke(Asking(socket), new SeatingAt(new HeldLiveSource()), new HeldSoundOnAir(), ledger, Impatient(), Running, Clock, new AlreadyChosen(LiveEncoder.Software), Wires());

        Assert.Equal(1L, Counted(ledger, LiveDeparture.SourceBroke).Times);
        Assert.Equal(1L, ledger.Read().Counted.Sum(counted => counted.Times));
        Assert.True(socket.Aborted);
    }

    [Fact]
    public async Task AWireWhoseCarryingThrewLeavesOneErrorCarryingWhatWasThrown()
    {
        var socket = new ScriptedWebSocket { ReceiveThrows = new NotSupportedException("nothing here knows this one") };
        RecordedStartup said = new();
        LiveDepartureLedger ledger = new(new HandTurnedClock(Opened), said.For<LiveDepartureLedger>());

        await LiveWire.Invoke(Asking(socket), new SeatingAt(new HeldLiveSource()), new HeldSoundOnAir(), ledger, Impatient(), Running, Clock, new AlreadyChosen(LiveEncoder.Software), Wires());

        SaidLine told = Assert.Single(said.Everything);

        Assert.Equal(LogLevel.Error, told.Level);
        Assert.StartsWith("A live wire on ", told.Text, StringComparison.Ordinal);
        Assert.Contains(nameof(NotSupportedException), told.Thrown, StringComparison.Ordinal);
        Assert.Contains("nothing here knows this one", told.Thrown, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AWireWhoseSourceThrewIsWrittenDownAsHavingEndedAndTheViewerIsToldWhyBeforeTheWireIsClosed()
    {
        ScriptedWebSocket socket = new();
        HeldLiveSource source = new();
        LiveDepartureLedger ledger = Ledger();

        source.Break(new NotSupportedException("nothing here knows this one"));

        await LiveWire.Invoke(Asking(socket), new SeatingAt(source), new HeldSoundOnAir(), ledger, Impatient(), Running, Clock, new AlreadyChosen(LiveEncoder.Software), Wires());

        LiveFrame said = LiveFrame.Read(Assert.Single(socket.Sent)).Frame!;

        Assert.Equal(1L, Counted(ledger, LiveDeparture.SourceBroke).Times);
        Assert.Equal(LiveSupplyEnd.DriverLost, LiveEndingReport.Read(said.Payload.Span).Report!.Why);
        Assert.Equal(WebSocketCloseStatus.InternalServerError, socket.Closed);
    }

    [Fact]
    public async Task AWireWhoseSourceThrewLeavesOneErrorCarryingWhatWasThrownAndStillClosesTheWire()
    {
        ScriptedWebSocket socket = new();
        HeldLiveSource source = new();
        RecordedStartup said = new();
        LiveDepartureLedger ledger = new(new HandTurnedClock(Opened), said.For<LiveDepartureLedger>());

        source.Break(new NotSupportedException("nothing here knows this one"));

        await LiveWire.Invoke(Asking(socket), new SeatingAt(source), new HeldSoundOnAir(), ledger, Impatient(), Running, Clock, new AlreadyChosen(LiveEncoder.Software), Wires());

        SaidLine told = Assert.Single(said.Everything);

        Assert.Equal(LogLevel.Error, told.Level);
        Assert.StartsWith("A live wire on ", told.Text, StringComparison.Ordinal);
        Assert.Contains("nothing here knows this one", told.Thrown, StringComparison.Ordinal);
        Assert.Equal(WebSocketCloseStatus.InternalServerError, socket.Closed);
    }

    [Fact]
    public async Task AWireTheViewerLeftLeavesOneLineAtInformationCarryingNothingThrown()
    {
        var socket = new ScriptedWebSocket { ReceiveThrows = new ObjectDisposedException(nameof(WebSocket)) };
        RecordedStartup said = new();
        LiveDepartureLedger ledger = new(new HandTurnedClock(Opened), said.For<LiveDepartureLedger>());

        await LiveWire.Invoke(Asking(socket), new SeatingAt(new HeldLiveSource()), new HeldSoundOnAir(), ledger, Impatient(), Running, Clock, new AlreadyChosen(LiveEncoder.Software), Wires());

        SaidLine told = Assert.Single(said.Everything);

        Assert.Equal(LogLevel.Information, told.Level);
        Assert.Equal(nameof(LiveDeparture.ViewerLeft), told.Only("Departure"));
        Assert.Empty(told.Thrown);
    }

    [Fact]
    public async Task HowLongAWireLastedIsWrittenDownEvenWhenCarryingItThrew()
    {
        var socket = new ScriptedWebSocket { ReceiveThrows = new NotSupportedException("nothing here knows this one") };
        HandTurnedClock clock = new(Opened);
        LiveDepartureLedger ledger = new(clock, NullLogger<LiveDepartureLedger>.Instance);

        await LiveWire.Invoke(Asking(socket), new SeatingAt(new HeldLiveSource()), new HeldSoundOnAir(), ledger, Impatient(), Running, clock, new AlreadyChosen(LiveEncoder.Software), Wires());

        Assert.NotNull(Counted(ledger, LiveDeparture.SourceBroke).Longest);
    }

    private static LiveDepartureLedger Ledger()
        => new(new HandTurnedClock(Opened), NullLogger<LiveDepartureLedger>.Instance);

    private static LiveDepartureCount Counted(LiveDepartureLedger ledger, LiveDeparture departure)
        => ledger.Read().Counted.Single(counted => counted.Departure == departure);

    private static LiveWireSettings Impatient()
        => new(betweenPings: TimeSpan.FromSeconds(30), writePatience: TimeSpan.FromSeconds(30));

    private static TimeProvider Clock => new HandTurnedClock(Opened);

    private static LiveWires Wires() => new(new LiveSessionSettings(), Clock);

    private static IHostApplicationLifetime Running => new NotStopping();

    private static HttpContext Asking(WebSocket socket)
    {
        DefaultHttpContext context = new();

        context.Request.Path = LiveWire.Path;
        context.Request.QueryString = new QueryString("?network=32736&service=1024&profile=720p30");
        context.Features.Set<IHttpWebSocketFeature>(new Accepting(socket));

        return context;
    }

    private sealed class Accepting(WebSocket socket) : IHttpWebSocketFeature
    {
        public bool IsWebSocketRequest => true;

        public Task<WebSocket> AcceptAsync(WebSocketAcceptContext context) => Task.FromResult(socket);
    }

    private sealed class NotStopping : IHostApplicationLifetime
    {
        public CancellationToken ApplicationStarted => CancellationToken.None;

        public CancellationToken ApplicationStopping => CancellationToken.None;

        public CancellationToken ApplicationStopped => CancellationToken.None;

        public void StopApplication()
        {
        }
    }
}
