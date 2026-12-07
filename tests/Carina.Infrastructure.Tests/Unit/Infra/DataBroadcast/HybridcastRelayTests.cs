using System.Net;
using System.Net.WebSockets;
using System.Text;

using Carina.Domain.DataBroadcast;
using Carina.Infrastructure.DataBroadcast;
using Carina.Infrastructure.Tests.Fixtures.DataBroadcast;

using Microsoft.Extensions.Logging;

namespace Carina.Infrastructure.Tests.Unit.Infra.DataBroadcast;

[Trait("Category", "Unit")]
public sealed class HybridcastRelayTests
{
    private const string Channel = "32736-1024";

    private const string Host = "hc.station.example.jp";

    private static readonly IPAddress Public = IPAddress.Parse("203.0.113.7");

    private static readonly HybridcastBoundary Boundary = HybridcastBoundary.Of(
        new Uri($"http://{Host}/p/index.html"),
        [new HybridcastPermission(0x1fff, ["http://station.example.jp", "ws://station.example.jp"])]);

    private static readonly HybridcastBoundary ReachingInwards = HybridcastBoundary.Of(
        new Uri($"http://{Host}/p/index.html"),
        [
            new HybridcastPermission(
                0x1fff,
                ["http://station.example.jp", "http://carina.example", "https://carina.example", "http://日本.example", "http://mirror.example"]),
        ]);

    private static readonly OwnHost Own = OwnHost.Of([new Uri("https://carina.example"), new Uri("https://日本.example")]);

    private static readonly IPAddress Mine = IPAddress.Parse("198.51.100.9");

    private static readonly string Ait =
        "<?xml version=\"1.0\" encoding=\"UTF-8\"?><isdb:ServiceDiscovery xmlns:isdb=\"urn:arib:isdb:2012\" xmlns:mhp=\"urn:dvb:mhp:2009\" xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\">"
        + "<isdb:ApplicationDiscovery DomainName=\"station.example.jp\"><isdb:ApplicationList><isdb:Application>"
        + "<isdb:applicationIdentifier><isdb:orgId>16</isdb:orgId><isdb:appId>1</isdb:appId></isdb:applicationIdentifier>"
        + "<isdb:applicationDescriptor><isdb:type><isdb:IsdbApp>ISDB-HTML</isdb:IsdbApp></isdb:type><isdb:controlCode>AUTOSTART</isdb:controlCode>"
        + "<isdb:mhpVersion><mhp:profile>1</mhp:profile><mhp:versionMajor>1</mhp:versionMajor><mhp:versionMinor>1</mhp:versionMinor><mhp:versionMicro>1</mhp:versionMicro></isdb:mhpVersion></isdb:applicationDescriptor>"
        + $"<isdb:applicationTransport xsi:type=\"isdb:HTTPTransportType\"><isdb:URLBase>http://{Host}/</isdb:URLBase></isdb:applicationTransport>"
        + "<isdb:applicationLocation>p/index.html</isdb:applicationLocation>"
        + "<isdb:applicationBoundaryAndPermissionDescriptor><isdb:boundaryAndPermission><isdb:permissionBitmap>1fff</isdb:permissionBitmap><isdb:managedURL>http://station.example.jp</isdb:managedURL></isdb:boundaryAndPermission></isdb:applicationBoundaryAndPermissionDescriptor>"
        + "</isdb:Application></isdb:ApplicationList></isdb:ApplicationDiscovery></isdb:ServiceDiscovery>";

    [Fact(DisplayName = "BR-BV-007: an AIT is fetched and read into the applications it names, whatever type the server gives it")]
    public async Task AnAitIsFetchedAndRead()
    {
        await using RelayRig rig = new(_ => CannedAnswer.Of(200, Encoding.UTF8.GetBytes(Ait), "Content-Type: application/X-arib-ait+xml; charset=\"utf-8\""));

        RelayedAit read = await rig.Relay.ReadAitAsync(Channel, $"http://{Host}/p/app.ait", CancellationToken.None);

        Assert.Equal(RelayResult.Answered, read.Result);
        Assert.Equal(200, read.HttpStatus);
        HybridcastApplication application = Assert.Single(read.Applications!);
        Assert.Equal(16u, application.OrgId);
        Assert.Equal((ushort)1, application.AppId);
        Assert.Equal(HybridcastControlCode.Autostart, application.ControlCode);
        Assert.Equal(new Uri($"http://{Host}/p/index.html"), application.EntryUrl);
        Assert.Equal(1, application.Profile);
        Assert.Equal(["http://station.example.jp"], Assert.Single(application.Boundary).ManagedUrls);
        Assert.Equal(BroadcasterRelaySettings.Default.UserAgent, Assert.Single(rig.Server.Heard).Headers["User-Agent"]);
    }

    [Fact(DisplayName = "BR-BV-007: an answer that is not an AIT is a server that answered with no applications to read")]
    public async Task AnAnswerThatIsNotAnAitHasNoApplications()
    {
        await using RelayRig rig = new(_ => CannedAnswer.Text(200, "<html></html>"));

        RelayedAit read = await rig.Relay.ReadAitAsync(Channel, $"http://{Host}/p/app.ait", CancellationToken.None);

        Assert.Equal(new RelayedAit(RelayResult.Answered, 200, null), read);
    }

    [Fact(DisplayName = "BR-BD-013: an AIT the server answers 404 for carries its status and nothing to read")]
    public async Task AnAitAnswered404CarriesItsStatus()
    {
        await using RelayRig rig = new(_ => CannedAnswer.Text(404, "gone"));

        RelayedAit read = await rig.Relay.ReadAitAsync(Channel, $"http://{Host}/p/app.ait", CancellationToken.None);

        Assert.Equal(new RelayedAit(RelayResult.Answered, 404, null), read);
    }

    [Fact(DisplayName = "BR-BV-007: an AIT larger than an AIT is allowed to be is refused as too large")]
    public async Task AnAitTooLargeIsRefused()
    {
        await using RelayRig rig = new(_ => CannedAnswer.Of(200, new byte[(256 * 1024) + 1]));

        RelayedAit read = await rig.Relay.ReadAitAsync(Channel, $"http://{Host}/p/app.ait", CancellationToken.None);

        Assert.Equal(RelayedAit.Failed(RelayResult.RefusedOrTooLarge), read);
    }

    [Fact(DisplayName = "BR-BD-011: an AIT at an address inside is refused and connects to nothing")]
    public async Task AnAitInsideIsRefused()
    {
        await using RelayRig rig = new(_ => CannedAnswer.Text(200, Ait));

        RelayedAit read = await rig.Relay.ReadAitAsync(Channel, "http://192.168.0.1/app.ait", CancellationToken.None);

        Assert.Equal(RelayedAit.Failed(RelayResult.RefusedOrTooLarge), read);
        Assert.Empty(rig.Network.Connected);
    }

    [Fact(DisplayName = "FR-016: a resource inside the boundary is relayed with its type and status, from where it was taken")]
    public async Task AResourceInsideTheBoundaryIsRelayed()
    {
        await using RelayRig rig = new(request => request.Target == "/p/old.js"
            ? CannedAnswer.Of(302, [], "Location: http://cdn.station.example.jp/p/new.js")
            : CannedAnswer.Of(200, "var a;"u8.ToArray(), "Content-Type: application/javascript; charset=utf-8"));

        RelayedBody fetched = await rig.Relay.FetchAsync(Channel, new Uri($"http://{Host}/p/old.js"), Boundary, CancellationToken.None);

        Assert.Equal(RelayResult.Answered, fetched.Result);
        Assert.Equal(200, fetched.HttpStatus);
        Assert.Equal("application/javascript; charset=utf-8", fetched.ContentType);
        Assert.Equal("var a;"u8.ToArray(), fetched.Body.ToArray());
        Assert.Equal(new Uri("http://cdn.station.example.jp/p/new.js"), fetched.At);
    }

    [Fact(DisplayName = "BR-BA-004: a resource outside the boundary is refused and connects to nothing")]
    public async Task AResourceOutsideTheBoundaryIsRefused()
    {
        await using RelayRig rig = new(_ => CannedAnswer.Text(200, "x"));

        RelayedBody fetched = await rig.Relay.FetchAsync(Channel, new Uri("http://elsewhere.example/a.js"), Boundary, CancellationToken.None);

        Assert.Equal(RelayResult.RefusedOrTooLarge, fetched.Result);
        Assert.Empty(rig.Network.Connected);
    }

    [Fact(DisplayName = "BR-BA-004: a redirect out of the boundary is not followed, and the answer that asked for it is handed back")]
    public async Task ARedirectOutOfTheBoundaryIsNotFollowed()
    {
        await using RelayRig rig = new(_ => CannedAnswer.Of(302, [], "Location: http://elsewhere.example/a.js"));

        RelayedBody fetched = await rig.Relay.FetchAsync(Channel, new Uri($"http://{Host}/p/a.js"), Boundary, CancellationToken.None);

        Assert.Equal(302, fetched.HttpStatus);
        Assert.Single(rig.Server.Heard);
    }

    [Fact(DisplayName = "BR-BD-011: a name inside the boundary that resolves inwards is still refused")]
    public async Task ANameThatResolvesInwardsIsRefused()
    {
        await using RelayRig rig = new(_ => CannedAnswer.Text(200, "x"));
        rig.Network.Names[Host] = [IPAddress.Parse("10.0.0.5")];

        RelayedBody fetched = await rig.Relay.FetchAsync(Channel, new Uri($"http://{Host}/p/a.js"), Boundary, CancellationToken.None);

        Assert.Equal(RelayResult.RefusedOrTooLarge, fetched.Result);
        Assert.Empty(rig.Network.Connected);
    }

    [Fact(DisplayName = "BR-BD-011: a resource larger than the relay takes back is refused as too large")]
    public async Task AResourceTooLargeIsRefused()
    {
        await using RelayRig rig = new(_ => CannedAnswer.Of(200, new byte[17]), settings => settings with { LargestReceived = 16 });

        RelayedBody fetched = await rig.Relay.FetchAsync(Channel, new Uri($"http://{Host}/p/a.png"), Boundary, CancellationToken.None);

        Assert.Equal(RelayedBody.Failed(RelayResult.RefusedOrTooLarge), fetched);
    }

    [Fact(DisplayName = "BR-BD-012: every exchange is written down by host and path, never by its query")]
    public async Task EveryExchangeIsWrittenDownWithoutItsQuery()
    {
        await using RelayRig rig = new(_ => CannedAnswer.Text(200, "x"));

        await rig.Relay.FetchAsync(Channel, new Uri($"http://{Host}/p/a.js?id=secret"), Boundary, CancellationToken.None);

        KeptLine line = Assert.Single(rig.Log.Lines);
        Assert.Equal(Channel, line.Values["Channel"]);
        Assert.Equal(Host, line.Values["Host"]);
        Assert.Equal("/p/a.js", line.Values["Path"]);
        Assert.Equal(RelayResult.Answered, line.Values["Result"]);
        Assert.Contains("ended Answered with status 200", line.Said, StringComparison.Ordinal);
        Assert.Equal(200, line.Values["Status"]);
        Assert.DoesNotContain("secret", line.Said, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "FR-016: a WebSocket inside the boundary is carried both ways on the subprotocol the server chose")]
    public async Task AWebSocketIsCarriedBothWays()
    {
        await using SocketRig rig = new(BroadcasterSocketStandIn.EchoAsync);

        RelayedSocket opened = await rig.Relay.OpenSocketAsync(Channel, new Uri($"ws://{Host}/live?id=1"), Boundary, ["hc.v1", "hc.v0"], CancellationToken.None);

        await using IHybridcastSocket socket = opened.Socket!;
        Assert.Equal("hc.v1", socket.SubProtocol);
        (WebSocket viewer, WebSocket player) = Pair();
        Task carried = socket.CarryAsync(viewer, CancellationToken.None);

        await player.SendAsync("hello"u8.ToArray(), WebSocketMessageType.Text, true, CancellationToken.None);
        Assert.Equal("echo:hello", await ReceiveTextAsync(player));
        await player.CloseAsync(WebSocketCloseStatus.NormalClosure, "bye", CancellationToken.None);
        await carried.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(WebSocketCloseStatus.NormalClosure, player.CloseStatus);
        IReadOnlyDictionary<string, string> heard = Assert.Single(rig.Server.Heard);
        Assert.Equal("GET /live?id=1 HTTP/1.1", heard["Request-Line"]);
        Assert.Equal(BroadcasterRelaySettings.Default.UserAgent, heard["User-Agent"]);
        Assert.False(heard.ContainsKey("Cookie"));
    }

    [Fact(DisplayName = "FR-016: a close from the broadcaster's server reaches the application with its status and reason")]
    public async Task ACloseFromTheServerReachesTheApplication()
    {
        await using SocketRig rig = new(async server =>
        {
            await server.CloseOutputAsync(WebSocketCloseStatus.PolicyViolation, "over", CancellationToken.None);
            await server.ReceiveAsync(new byte[16], CancellationToken.None);
        });

        RelayedSocket opened = await rig.Relay.OpenSocketAsync(Channel, new Uri($"ws://{Host}/live"), Boundary, [], CancellationToken.None);
        await using IHybridcastSocket socket = opened.Socket!;
        (WebSocket viewer, WebSocket player) = Pair();
        Task carried = socket.CarryAsync(viewer, CancellationToken.None);

        WebSocketReceiveResult received = await player.ReceiveAsync(new byte[16], CancellationToken.None);
        await player.CloseOutputAsync(WebSocketCloseStatus.PolicyViolation, "over", CancellationToken.None);
        await carried.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(WebSocketMessageType.Close, received.MessageType);
        Assert.Equal(WebSocketCloseStatus.PolicyViolation, player.CloseStatus);
        Assert.Equal("over", player.CloseStatusDescription);
        KeptLine line = Assert.Single(rig.Log.Lines);
        Assert.Equal("/live", line.Values["Path"]);
    }

    [Theory(DisplayName = "a WebSocket one way of which breaks is written down as disconnected by name, whichever way the other one ends once both sides are closed")]
    [InlineData("socket")]
    [InlineData("disposed")]
    [InlineData("stream")]
    public async Task AWebSocketOneWayOfWhichBreaksIsWrittenDownAsDisconnected(string otherWayEndsWith)
    {
        await using SocketRig rig = new(SayOneThingAsync);
        RelayedSocket opened = await rig.Relay.OpenSocketAsync(Channel, new Uri($"ws://{Host}/live"), Boundary, [], CancellationToken.None);
        await using IHybridcastSocket socket = opened.Socket!;
        using ViewerWhoseSendingBreaks viewer = new(otherWayEndsWith switch
        {
            "socket" => new WebSocketException(WebSocketError.InvalidState),
            "disposed" => new ObjectDisposedException(nameof(WebSocket)),
            _ => new IOException("the stream went away"),
        });

        await socket.CarryAsync(viewer, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));

        KeptLine line = Assert.Single(rig.Log.Lines);
        Assert.Equal((LogLevel.Information, RelayResult.Disconnected), (line.Level, line.Values["Result"]));
        Assert.Contains("ended Disconnected", line.Said, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a WebSocket the other way of which ends with something nobody expects throws it to whoever carries the socket")]
    public async Task AWebSocketTheOtherWayOfWhichEndsUnexpectedlyThrows()
    {
        await using SocketRig rig = new(SayOneThingAsync);
        RelayedSocket opened = await rig.Relay.OpenSocketAsync(Channel, new Uri($"ws://{Host}/live"), Boundary, [], CancellationToken.None);
        await using IHybridcastSocket socket = opened.Socket!;
        InvalidOperationException unexpected = new("a mistake in the relay");
        using ViewerWhoseSendingBreaks viewer = new(unexpected);

        Exception thrown = await Assert.ThrowsAsync<InvalidOperationException>(
            () => socket.CarryAsync(viewer, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10)));

        Assert.Same(unexpected, thrown);
        Assert.Empty(rig.Log.Lines);
    }

    [Fact(DisplayName = "a WebSocket one way of which ends with something nobody expects is closed on both sides, and the other way is waited for before it is thrown")]
    public async Task AWebSocketOneWayOfWhichEndsUnexpectedlyIsClosedAndWaitedForBeforeThrowing()
    {
        await using SocketRig rig = new(SayOneThingAsync);
        RelayedSocket opened = await rig.Relay.OpenSocketAsync(Channel, new Uri($"ws://{Host}/live"), Boundary, [], CancellationToken.None);
        await using IHybridcastSocket socket = opened.Socket!;
        InvalidOperationException unexpected = new("a mistake in the relay");
        using ViewerWhoseSendingBreaks viewer = new(new WebSocketException(WebSocketError.InvalidState), unexpected);

        Exception thrown = await Assert.ThrowsAsync<InvalidOperationException>(
            () => socket.CarryAsync(viewer, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10)));

        Assert.Same(unexpected, thrown);
        Assert.Equal(WebSocketState.Aborted, viewer.State);
        Assert.True(viewer.SendingEnded);
        Assert.Empty(rig.Log.Lines);
    }

    [Fact(DisplayName = "a WebSocket both ways of which end with something nobody expects throws both, the one that ended first before the other")]
    public async Task AWebSocketBothWaysOfWhichEndUnexpectedlyThrowsBoth()
    {
        await using SocketRig rig = new(SayOneThingAsync);
        RelayedSocket opened = await rig.Relay.OpenSocketAsync(Channel, new Uri($"ws://{Host}/live"), Boundary, [], CancellationToken.None);
        await using IHybridcastSocket socket = opened.Socket!;
        InvalidOperationException first = new("a mistake in the relay");
        ArgumentException second = new("another mistake in the relay");
        using ViewerWhoseSendingBreaks viewer = new(second, first);

        AggregateException thrown = await Assert.ThrowsAsync<AggregateException>(
            () => socket.CarryAsync(viewer, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10)));

        Assert.Equal([first, second], thrown.InnerExceptions);
        Assert.True(viewer.SendingEnded);
        Assert.Empty(rig.Log.Lines);
    }

    [Theory(DisplayName = "BR-BA-004: a WebSocket outside the boundary, on another port or not a WebSocket at all is refused before connecting")]
    [InlineData("ws://elsewhere.example/live")]
    [InlineData("ws://station.example.jp:8080/live")]
    [InlineData("http://station.example.jp/live")]
    [InlineData("ws://10.0.0.1/live")]
    public async Task AWebSocketOutsideIsRefused(string address)
    {
        await using SocketRig rig = new(BroadcasterSocketStandIn.EchoAsync);

        RelayedSocket opened = await rig.Relay.OpenSocketAsync(Channel, new Uri(address), Boundary, [], CancellationToken.None);

        Assert.Equal(RelayedSocket.Failed(RelayResult.RefusedOrTooLarge), opened);
        Assert.Empty(rig.Network.Connected);
    }

    [Fact(DisplayName = "BR-BD-011: a body the application posts inside the boundary is sent with the type it named, and the answer is handed back as a fetch's is")]
    public async Task ABodyPostedInsideTheBoundaryIsSentWithItsType()
    {
        await using RelayRig rig = new(_ => CannedAnswer.Of(200, "{\"ok\":true}"u8.ToArray(), "Content-Type: application/json"));

        RelayedBody answered = await rig.Relay.PostAsync(
            Channel,
            new Uri($"http://{Host}/p/vote"),
            Boundary,
            new PostedBody("choice=2"u8.ToArray(), "application/x-www-form-urlencoded; charset=UTF-8"),
            CancellationToken.None);

        HeardRequest heard = Assert.Single(rig.Server.Heard);
        Assert.Equal("POST", heard.Method);
        Assert.Equal("/p/vote", heard.Target);
        Assert.Equal("application/x-www-form-urlencoded; charset=UTF-8", heard.Headers["Content-Type"]);
        Assert.Equal("choice=2"u8.ToArray(), heard.Body);
        Assert.Equal(BroadcasterRelaySettings.Default.UserAgent, heard.Headers["User-Agent"]);
        Assert.Equal(RelayResult.Answered, answered.Result);
        Assert.Equal(200, answered.HttpStatus);
        Assert.Equal("application/json", answered.ContentType);
        Assert.Equal("{\"ok\":true}"u8.ToArray(), answered.Body.ToArray());
        Assert.Equal(new Uri($"http://{Host}/p/vote"), answered.At);
    }

    [Fact(DisplayName = "BR-BD-011: a body that names no type is sent with none")]
    public async Task ABodyThatNamesNoTypeIsSentWithNone()
    {
        await using RelayRig rig = new(_ => CannedAnswer.Text(204, string.Empty));

        RelayedBody answered = await rig.Relay.PostAsync(Channel, new Uri($"http://{Host}/p/beacon"), Boundary, new PostedBody(ReadOnlyMemory<byte>.Empty, null), CancellationToken.None);

        HeardRequest heard = Assert.Single(rig.Server.Heard);
        Assert.Equal("POST", heard.Method);
        Assert.False(heard.Headers.ContainsKey("Content-Type"));
        Assert.Empty(heard.Body);
        Assert.Equal(204, answered.HttpStatus);
    }

    [Fact(DisplayName = "BR-BD-011: a posted body of 16 KiB is sent, as the document relay's is, and one byte more is refused and never leaves")]
    public async Task APostedBodyOverSixteenKibIsRefused()
    {
        await using RelayRig rig = new(_ => CannedAnswer.Text(200, "1"));
        byte[] most = new byte[BroadcasterRelaySettings.Default.LargestSent];

        RelayedBody within = await rig.Relay.PostAsync(Channel, new Uri($"http://{Host}/p/vote"), Boundary, new PostedBody(most, "application/octet-stream"), CancellationToken.None);
        RelayedBody over = await rig.Relay.PostAsync(Channel, new Uri($"http://{Host}/p/vote"), Boundary, new PostedBody(new byte[most.Length + 1], "application/octet-stream"), CancellationToken.None);

        Assert.Equal(BroadcasterRelaySettings.Default.LargestSent, HybridcastRelaySettings.Default.LargestSent);
        Assert.Equal(RelayResult.Answered, within.Result);
        Assert.Equal(RelayedBody.Failed(RelayResult.RefusedOrTooLarge), over);
        Assert.Equal(most.Length, Assert.Single(rig.Server.Heard).Body.Length);
    }

    [Theory(DisplayName = "BR-BD-011: a post outside the boundary, to an address inside, to this installation or naming a type that cannot be read is refused and connects to nothing")]
    [InlineData("http://elsewhere.example/p/vote", "text/plain")]
    [InlineData("http://10.0.0.1/p/vote", "text/plain")]
    [InlineData("http://carina.example/api/health", "text/plain")]
    [InlineData("http://hc.station.example.jp:8080/p/vote", "text/plain")]
    [InlineData("http://hc.station.example.jp/p/vote", "not a type")]
    [InlineData("http://hc.station.example.jp/p/vote", "text/plain\r\nCookie: a=1")]
    public async Task APostOutsideIsRefused(string address, string type)
    {
        await using RelayRig rig = new(_ => CannedAnswer.Text(200, "1"));

        RelayedBody refused = await rig.Relay.PostAsync(Channel, new Uri(address), ReachingInwards, new PostedBody("a=1"u8.ToArray(), type), CancellationToken.None);

        Assert.Equal(RelayedBody.Failed(RelayResult.RefusedOrTooLarge), refused);
        Assert.Empty(rig.Network.Connected);
    }

    [Fact(DisplayName = "BR-BD-011: what goes to the server names its host, the relay and, with a body, its type and length, and nothing else")]
    public async Task WhatGoesToTheServerNamesNothingElse()
    {
        await using RelayRig rig = new(_ => CannedAnswer.Text(200, "1"));

        await rig.Relay.FetchAsync(Channel, new Uri($"http://{Host}/p/list.json"), Boundary, CancellationToken.None);
        await rig.Relay.PostAsync(Channel, new Uri($"http://{Host}/p/vote"), Boundary, new PostedBody("a=1"u8.ToArray(), "text/plain"), CancellationToken.None);

        HeardRequest[] heard = [.. rig.Server.Heard];
        Assert.Equal(["Host", "User-Agent"], heard[0].Headers.Keys.Order(StringComparer.OrdinalIgnoreCase));
        Assert.Equal(["Content-Length", "Content-Type", "Host", "User-Agent"], heard[1].Headers.Keys.Order(StringComparer.OrdinalIgnoreCase));
    }

    [Fact(DisplayName = "BR-BD-011: no cookie is sent with a post, and one the server sets is never sent back")]
    public async Task NoCookieIsSentWithAPost()
    {
        await using RelayRig rig = new(_ => CannedAnswer.Of(200, "1"u8.ToArray(), "Content-Type: text/plain", "Set-Cookie: session=kept; Path=/"));

        await rig.Relay.PostAsync(Channel, new Uri($"http://{Host}/p/vote"), Boundary, new PostedBody("a=1"u8.ToArray(), "text/plain"), CancellationToken.None);
        await rig.Relay.PostAsync(Channel, new Uri($"http://{Host}/p/vote"), Boundary, new PostedBody("a=2"u8.ToArray(), "text/plain"), CancellationToken.None);

        Assert.Equal(2, rig.Server.Heard.Count);
        Assert.All(rig.Server.Heard, heard => Assert.False(heard.Headers.ContainsKey("Cookie")));
    }

    [Fact(DisplayName = "BR-BD-011: a 307 inside the boundary keeps the post and its body, and a 303 turns it into a GET with none")]
    public async Task ARedirectKeepsOrDropsThePostAsTheStatusSays()
    {
        await using RelayRig rig = new(request => request.Target switch
        {
            "/p/kept" => CannedAnswer.Of(307, [], "Location: /p/landed"),
            "/p/seen" => CannedAnswer.Of(303, [], "Location: http://cdn.station.example.jp/p/landed"),
            _ => CannedAnswer.Text(200, "here"),
        });

        await rig.Relay.PostAsync(Channel, new Uri($"http://{Host}/p/kept"), Boundary, new PostedBody("a=1"u8.ToArray(), "text/plain"), CancellationToken.None);
        await rig.Relay.PostAsync(Channel, new Uri($"http://{Host}/p/seen"), Boundary, new PostedBody("a=2"u8.ToArray(), "text/plain"), CancellationToken.None);

        Assert.Equal(
            ["POST /p/kept a=1", "POST /p/landed a=1", "POST /p/seen a=2", "GET /p/landed "],
            rig.Server.Heard.Select(heard => $"{heard.Method} {heard.Target} {Encoding.ASCII.GetString(heard.Body)}"));
    }

    [Fact(DisplayName = "BR-BD-012: a post is written down by host, path, method and sizes, never by its query or its body")]
    public async Task APostIsWrittenDownWithoutItsQueryOrBody()
    {
        await using RelayRig rig = new(_ => CannedAnswer.Text(200, "answered-secret"));

        await rig.Relay.PostAsync(Channel, new Uri($"http://{Host}/p/vote?id=query-secret"), Boundary, new PostedBody("card=body-secret"u8.ToArray(), "text/plain"), CancellationToken.None);

        KeptLine line = Assert.Single(rig.Log.Lines);
        Assert.Equal(Channel, line.Values["Channel"]);
        Assert.Equal("POST", line.Values["Method"]);
        Assert.Equal(Host, line.Values["Host"]);
        Assert.Equal("/p/vote", line.Values["Path"]);
        Assert.Equal(RelayResult.Answered, line.Values["Result"]);
        Assert.Contains("ended Answered with status 200", line.Said, StringComparison.Ordinal);
        Assert.Equal(200, line.Values["Status"]);
        Assert.Equal(16L, line.Values["Sent"]);
        Assert.Equal(15L, line.Values["Received"]);
        Assert.DoesNotContain("secret", line.Said, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "BR-BD-011: an AIT at this installation's own host is refused whatever its case, trailing dot or port, and nothing is resolved or connected to")]
    [InlineData("http://carina.example/app.ait")]
    [InlineData("https://Carina.Example./app.ait")]
    [InlineData("http://carina.example:443/app.ait")]
    [InlineData("http://xn--wgv71a.example/app.ait")]
    public async Task AnAitAtItsOwnHostIsRefused(string uri)
    {
        await using RelayRig rig = new(_ => CannedAnswer.Text(200, Ait));

        RelayedAit read = await rig.Relay.ReadAitAsync(Channel, uri, CancellationToken.None);

        Assert.Equal(RelayedAit.Failed(RelayResult.RefusedOrTooLarge), read);
        Assert.Empty(rig.Network.Resolved);
        Assert.Empty(rig.Network.Connected);
    }

    [Theory(DisplayName = "BR-BD-011: a resource at this installation's own host is refused even where the boundary takes it in, and nothing is resolved or connected to")]
    [InlineData("http://carina.example/api/health")]
    [InlineData("https://CARINA.example/p/a.js")]
    [InlineData("http://日本.example/p/a.js")]
    public async Task AResourceAtItsOwnHostIsRefusedInsideTheBoundary(string uri)
    {
        await using RelayRig rig = new(_ => CannedAnswer.Text(200, "x"));

        RelayedBody fetched = await rig.Relay.FetchAsync(Channel, new Uri(uri), ReachingInwards, CancellationToken.None);

        Assert.Equal(RelayedBody.Failed(RelayResult.RefusedOrTooLarge), fetched);
        Assert.Empty(rig.Network.Resolved);
        Assert.Empty(rig.Network.Connected);
    }

    [Theory(DisplayName = "BR-BD-011: a redirect inside the boundary to this installation's own host is not followed, and the answer that asked for it is handed back")]
    [InlineData("http://carina.example/api/health")]
    [InlineData("https://Carina.Example.:443/api/health")]
    public async Task ARedirectToItsOwnHostIsNotFollowed(string location)
    {
        await using RelayRig rig = new(_ => CannedAnswer.Of(302, [], $"Location: {location}"));

        RelayedBody fetched = await rig.Relay.FetchAsync(Channel, new Uri($"http://{Host}/p/a.js"), ReachingInwards, CancellationToken.None);

        Assert.Equal(RelayResult.Answered, fetched.Result);
        Assert.Equal(302, fetched.HttpStatus);
        Assert.Single(rig.Server.Heard);
        Assert.Equal([Host], rig.Network.Resolved);
    }

    [Fact(DisplayName = "BR-BD-011: a redirect inside the boundary to a name that resolves to this machine is refused as the connection opens")]
    public async Task ARedirectToANameResolvingToThisMachineIsRefused()
    {
        await using RelayRig rig = new(_ => CannedAnswer.Of(302, [], "Location: http://mirror.example/api/health"));
        rig.Network.Names["mirror.example"] = [Mine];

        RelayedBody fetched = await rig.Relay.FetchAsync(Channel, new Uri($"http://{Host}/p/a.js"), ReachingInwards, CancellationToken.None);

        Assert.Equal(RelayedBody.Failed(RelayResult.RefusedOrTooLarge), fetched);
        Assert.Single(rig.Server.Heard);
        Assert.Single(rig.Network.Connected);
    }

    [Theory(DisplayName = "BR-BD-011: a WebSocket to this installation's own host is refused before anything is resolved or connected to, even where the boundary takes it in")]
    [InlineData("ws://carina.example/live")]
    [InlineData("ws://Carina.Example/live")]
    [InlineData("wss://carina.example/live")]
    [InlineData("ws://日本.example/live")]
    public async Task AWebSocketToItsOwnHostIsRefused(string address)
    {
        await using SocketRig rig = new(BroadcasterSocketStandIn.EchoAsync);

        RelayedSocket opened = await rig.Relay.OpenSocketAsync(Channel, new Uri(address), ReachingInwards, [], CancellationToken.None);

        Assert.Equal(RelayedSocket.Failed(RelayResult.RefusedOrTooLarge), opened);
        Assert.Empty(rig.Network.Resolved);
        Assert.Empty(rig.Network.Connected);
        Assert.Empty(rig.Server.Heard);
    }

    [Fact(DisplayName = "BR-BD-011: a WebSocket to a name that resolves to this machine is refused as the connection opens, and gives its place back")]
    public async Task AWebSocketToANameResolvingToThisMachineIsRefused()
    {
        await using SocketRig rig = new(BroadcasterSocketStandIn.EchoAsync, settings => settings with { SocketsAtOnce = 1 });
        rig.Network.Names["mirror.example"] = [Mine];

        RelayedSocket refused = await rig.Relay.OpenSocketAsync(Channel, new Uri("ws://mirror.example/live"), ReachingInwards, [], CancellationToken.None);
        RelayedSocket after = await rig.Relay.OpenSocketAsync(Channel, new Uri($"ws://{Host}/live"), Boundary, [], CancellationToken.None);

        Assert.Equal(RelayedSocket.Failed(RelayResult.RefusedOrTooLarge), refused);
        Assert.Equal(["mirror.example", Host], rig.Network.Resolved);
        Assert.Single(rig.Network.Connected);
        Assert.NotNull(after.Socket);
        await after.Socket!.DisposeAsync();
    }

    [Fact(DisplayName = "BR-BD-011: a channel holds a bounded number of WebSockets open at once")]
    public async Task AChannelHoldsABoundedNumberOfWebSockets()
    {
        await using SocketRig rig = new(BroadcasterSocketStandIn.EchoAsync, settings => settings with { SocketsAtOnce = 1 });

        RelayedSocket first = await rig.Relay.OpenSocketAsync(Channel, new Uri($"ws://{Host}/live"), Boundary, [], CancellationToken.None);
        RelayedSocket second = await rig.Relay.OpenSocketAsync(Channel, new Uri($"ws://{Host}/live"), Boundary, [], CancellationToken.None);
        await first.Socket!.DisposeAsync();
        RelayedSocket third = await rig.Relay.OpenSocketAsync(Channel, new Uri($"ws://{Host}/live"), Boundary, [], CancellationToken.None);

        Assert.Equal(RelayedSocket.Failed(RelayResult.RefusedOrTooLarge), second);
        Assert.NotNull(third.Socket);
        await third.Socket!.DisposeAsync();
    }

    [Fact(DisplayName = "BR-BD-011: a WebSocket whose asking was called off while the server was being reached gives its place back")]
    public async Task ACalledOffWebSocketGivesItsPlaceBack()
    {
        await using SocketRig rig = new(BroadcasterSocketStandIn.EchoAsync, settings => settings with { SocketsAtOnce = 1 });
        using CancellationTokenSource calledOff = new();
        await calledOff.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => rig.Relay.OpenSocketAsync(Channel, new Uri($"ws://{Host}/live"), Boundary, [], calledOff.Token));
        RelayedSocket after = await rig.Relay.OpenSocketAsync(Channel, new Uri($"ws://{Host}/live"), Boundary, [], CancellationToken.None);

        Assert.NotNull(after.Socket);
        await after.Socket!.DisposeAsync();
    }

    [Theory(DisplayName = "BR-BD-011: a WebSocket asked for on a subprotocol that cannot be named gives its place back")]
    [InlineData("hc.v1", "hc.v1")]
    [InlineData(" ", null)]
    [InlineData("", null)]
    public async Task AnUnnamableSubprotocolGivesItsPlaceBack(string first, string? second)
    {
        await using SocketRig rig = new(BroadcasterSocketStandIn.EchoAsync, settings => settings with { SocketsAtOnce = 1 });
        string[] offered = second is null ? [first] : [first, second];

        await Assert.ThrowsAnyAsync<ArgumentException>(
            () => rig.Relay.OpenSocketAsync(Channel, new Uri($"ws://{Host}/live"), Boundary, offered, CancellationToken.None));
        RelayedSocket after = await rig.Relay.OpenSocketAsync(Channel, new Uri($"ws://{Host}/live"), Boundary, [], CancellationToken.None);

        Assert.NotNull(after.Socket);
        await after.Socket!.DisposeAsync();
    }

    [Fact(DisplayName = "BR-BD-011: a message larger than the relay carries closes both sides as too big")]
    public async Task AMessageTooLargeClosesBothSides()
    {
        await using SocketRig rig = new(BroadcasterSocketStandIn.EchoAsync, settings => settings with { LargestMessage = 4 });

        RelayedSocket opened = await rig.Relay.OpenSocketAsync(Channel, new Uri($"ws://{Host}/live"), Boundary, [], CancellationToken.None);
        await using IHybridcastSocket socket = opened.Socket!;
        (WebSocket viewer, WebSocket player) = Pair();
        Task carried = socket.CarryAsync(viewer, CancellationToken.None);

        await player.SendAsync("hello"u8.ToArray(), WebSocketMessageType.Text, true, CancellationToken.None);
        WebSocketReceiveResult received = await player.ReceiveAsync(new byte[16], CancellationToken.None);
        await player.CloseOutputAsync(WebSocketCloseStatus.MessageTooBig, null, CancellationToken.None);
        await carried.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(WebSocketMessageType.Close, received.MessageType);
        Assert.Equal(WebSocketCloseStatus.MessageTooBig, player.CloseStatus);
    }

    private static (WebSocket Viewer, WebSocket Player) Pair()
    {
        (Stream one, Stream other) = DuplexPipe.Pair();

        return (
            WebSocket.CreateFromStream(one, new WebSocketCreationOptions { IsServer = true }),
            WebSocket.CreateFromStream(other, new WebSocketCreationOptions { IsServer = false }));
    }

    private static async Task<string> ReceiveTextAsync(WebSocket socket)
    {
        byte[] buffer = new byte[256];
        WebSocketReceiveResult received = await socket.ReceiveAsync(buffer, CancellationToken.None);

        return Encoding.UTF8.GetString(buffer, 0, received.Count);
    }

    private static async Task SayOneThingAsync(WebSocket server)
    {
        await server.SendAsync("x"u8.ToArray(), WebSocketMessageType.Text, true, CancellationToken.None);

        try
        {
            await server.ReceiveAsync(new byte[16], CancellationToken.None);
        }
        catch (WebSocketException)
        {
        }
    }

    private sealed class ViewerWhoseSendingBreaks(Exception breaksWith, Exception? receivingBreaksWith = null) : WebSocket
    {
        private readonly TaskCompletionSource sending = new(TaskCreationOptions.RunContinuationsAsynchronously);

        private readonly TaskCompletionSource aborted = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override WebSocketCloseStatus? CloseStatus => null;

        public override string? CloseStatusDescription => null;

        public override WebSocketState State => aborted.Task.IsCompleted ? WebSocketState.Aborted : WebSocketState.Open;

        public override string? SubProtocol => null;

        public bool SendingEnded { get; private set; }

        public override void Abort() => aborted.TrySetResult();

        public override Task CloseAsync(WebSocketCloseStatus closeStatus, string? statusDescription, CancellationToken cancellationToken)
            => Task.CompletedTask;

        public override Task CloseOutputAsync(WebSocketCloseStatus closeStatus, string? statusDescription, CancellationToken cancellationToken)
            => Task.CompletedTask;

        public override void Dispose()
        {
        }

        public override async Task<WebSocketReceiveResult> ReceiveAsync(ArraySegment<byte> buffer, CancellationToken cancellationToken)
        {
            await sending.Task;

            throw receivingBreaksWith ?? new WebSocketException(WebSocketError.ConnectionClosedPrematurely);
        }

        public override async Task SendAsync(
            ArraySegment<byte> buffer,
            WebSocketMessageType messageType,
            bool endOfMessage,
            CancellationToken cancellationToken)
        {
            sending.TrySetResult();
            await aborted.Task;
            SendingEnded = true;

            throw breaksWith;
        }
    }

    private sealed class RelayRig : IAsyncDisposable
    {
        public RelayRig(Func<HeardRequest, CannedAnswer> answer, Func<HybridcastRelaySettings, HybridcastRelaySettings>? adjust = null)
        {
            Server = new BroadcasterServerStandIn(answer);
            Network = new PointedNetwork(Server.Port);
            Network.Names[Host] = [Public];
            Network.Names["cdn.station.example.jp"] = [Public];
            Network.Names["elsewhere.example"] = [IPAddress.Parse("198.51.100.20")];
            Network.Names["carina.example"] = [Public];
            Network.Names["xn--wgv71a.example"] = [Public];
            Network.Mine.Add(Mine);
            Relay = new HybridcastRelay(Network, Own, (adjust ?? (given => given))(HybridcastRelaySettings.Default), TimeProvider.System, Log);
        }

        public BroadcasterServerStandIn Server { get; }

        public PointedNetwork Network { get; }

        public KeptHybridcastLog Log { get; } = new();

        public HybridcastRelay Relay { get; }

        public async ValueTask DisposeAsync()
        {
            Relay.Dispose();
            await Server.DisposeAsync();
        }
    }

    private sealed class SocketRig : IAsyncDisposable
    {
        public SocketRig(Func<WebSocket, Task> serve, Func<HybridcastRelaySettings, HybridcastRelaySettings>? adjust = null)
        {
            Server = new BroadcasterSocketStandIn(serve);
            Network = new PointedNetwork(Server.Port);
            Network.Names[Host] = [Public];
            Network.Names["carina.example"] = [Public];
            Network.Names["xn--wgv71a.example"] = [Public];
            Network.Mine.Add(Mine);
            Relay = new HybridcastRelay(Network, Own, (adjust ?? (given => given))(HybridcastRelaySettings.Default), TimeProvider.System, Log);
        }

        public BroadcasterSocketStandIn Server { get; }

        public PointedNetwork Network { get; }

        public KeptHybridcastLog Log { get; } = new();

        public HybridcastRelay Relay { get; }

        public async ValueTask DisposeAsync()
        {
            Relay.Dispose();
            await Server.DisposeAsync();
        }
    }
}

internal sealed class KeptHybridcastLog : ILogger<HybridcastRelay>
{
    public System.Collections.Concurrent.ConcurrentQueue<KeptLine> Lines { get; } = new();

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(
        LogLevel logLevel,
        EventId eventId,
        TState state,
        Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        IReadOnlyDictionary<string, object?> values = state is IEnumerable<KeyValuePair<string, object?>> pairs
            ? pairs.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal)
            : new Dictionary<string, object?>();

        Lines.Enqueue(new KeptLine(logLevel, formatter(state, exception), values));
    }
}
