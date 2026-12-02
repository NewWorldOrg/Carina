using System.Net.WebSockets;

using Carina.Api.Authentication;
using Carina.Api.Common;
using Carina.Api.Controllers.Live;
using Carina.Api.Services;
using Carina.Domain.Auth;
using Carina.Domain.DataBroadcast;

namespace Carina.Api.Live;

public static class HybridcastSocketDelivery
{
    public const string Path = "/api/live/{networkId:int}-{serviceId:int}/data-broadcast/ws/{ticket:length(43)}";

    public const string OnlyAWebSocket = "This is opened as a WebSocket.";

    public const string WhatIsCarried = "An application names the ws or wss address it connects to as uri.";

    public const string OnlyFromTheFrame = "A WebSocket is opened only from the application's frame.";

    public const string HybridcastWasTurnedOff = "Hybridcast was turned off in the viewing settings.";

    public static readonly TimeSpan LongestClose = TimeSpan.FromSeconds(2);

    public static string RelayOf(int networkId, int serviceId, string ticket) => $"/api/live/{networkId}-{serviceId}/data-broadcast/ws/{ticket}";

    public static Task Invoke(HttpContext context, int networkId, int serviceId, string? uri, DataBroadcastRelayService relay)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(relay);

        if (LiveDataBroadcastChannel.Read(networkId, serviceId) is not { } channel)
        {
            return HybridcastAppDelivery.RefuseAsync(context, StatusCodes.Status400BadRequest, LiveDataBroadcastChannel.TheChannelsThereAre);
        }

        if (!context.WebSockets.IsWebSocketRequest)
        {
            return HybridcastAppDelivery.RefuseAsync(context, StatusCodes.Status400BadRequest, OnlyAWebSocket);
        }

        if (RequestOrigin.NamesSomewhereElse(context.Request) && !RequestOrigin.IsOpaque(context.Request))
        {
            return HybridcastAppDelivery.RefuseAsync(context, StatusCodes.Status403Forbidden, OnlyFromTheFrame);
        }

        return context.RequestServices
            .GetRequiredService<PlaybackTicketGate>()
            .AdmitForAsLongAsTheGrantLastsAsync(
                context,
                DataBroadcastRelayService.ApplicationTargetOf(channel.Network, channel.Service),
                (viewer, _) => ServeAsync(context, channel, viewer, uri, relay));
    }

    private static async Task ServeAsync(
        HttpContext context,
        LiveDataBroadcastChannel channel,
        Subject viewer,
        string? uri,
        DataBroadcastRelayService relay)
    {
        ServiceResult<HybridcastLaunch, DataBroadcastRelayRefusal> found = relay.LaunchFor(
            channel.Network,
            channel.Service,
            PlaybackTicketCarrier.OfferedBy(context.Request),
            viewer);

        if (found.Data is not { } launch)
        {
            await HybridcastAppDelivery.RefuseAsync(context, StatusCodes.Status403Forbidden, found.ErrorMessage!);

            return;
        }

        if (!Uri.TryCreate(uri, UriKind.Absolute, out Uri? address))
        {
            await HybridcastAppDelivery.RefuseAsync(context, StatusCodes.Status400BadRequest, WhatIsCarried);

            return;
        }

        ServiceResult<RelayedSocket, DataBroadcastRelayRefusal> opened = await relay.OpenApplicationSocketAsync(
            launch,
            address,
            [.. context.WebSockets.WebSocketRequestedProtocols],
            context.RequestAborted);

        if (!opened.IsSuccess)
        {
            await HybridcastAppDelivery.RefuseAsync(context, LiveDataBroadcastChannel.StatusOf(opened.ErrorType), opened.ErrorMessage!);

            return;
        }

        await CarryAsync(context, opened.Data!, relay.EndingOf(PlaybackTicketCarrier.OfferedBy(context.Request)).Data);
    }

    private static async Task CarryAsync(HttpContext context, RelayedSocket opened, CancellationToken ending)
    {
        if (opened.Socket is not { } socket)
        {
            await HybridcastAppDelivery.RefuseAsync(
                context,
                StatusCodes.Status502BadGateway,
                $"{HybridcastAppDelivery.ServerOutOfReach} ({(int)opened.Result}, {opened.HttpStatus?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "no status"})");

            return;
        }

        await using (socket)
        {
            using WebSocket viewer = await context.WebSockets.AcceptWebSocketAsync(new WebSocketAcceptContext { SubProtocol = socket.SubProtocol });
            using CancellationTokenSource carrying = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted, ending);

            try
            {
                await socket.CarryAsync(viewer, carrying.Token);
            }
            catch (OperationCanceledException) when (ending.IsCancellationRequested)
            {
            }

            if (ending.IsCancellationRequested)
            {
                await EndAsync(viewer);
            }
        }
    }

    private static async Task EndAsync(WebSocket viewer)
    {
        if (viewer.State is WebSocketState.Open or WebSocketState.CloseReceived)
        {
            using CancellationTokenSource closing = new(LongestClose);

            try
            {
                await viewer.CloseOutputAsync(WebSocketCloseStatus.PolicyViolation, HybridcastWasTurnedOff, closing.Token);

                return;
            }
            catch (Exception failed) when (failed is WebSocketException or OperationCanceledException)
            {
            }
        }

        viewer.Abort();
    }
}
