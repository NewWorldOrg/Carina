using System.Net.WebSockets;

using Carina.Api.Authentication;
using Carina.Api.Playback;
using Carina.Api.Responder;
using Carina.Domain.Auth;
using Carina.Domain.Streaming;

using SessionId = Puppis.Contracts.SessionId;

namespace Carina.Api.Live;

public static class LiveWire
{
    public const string Path = "/api/live/ws";

    public static async Task Invoke(
        HttpContext context,
        ILiveSessionManager sessions,
        ISoundOnAir onAir,
        ILiveDepartureLedger departures,
        LiveWireSettings settings,
        IHostApplicationLifetime running,
        TimeProvider clock,
        ILiveEncoderSelector encoders,
        LiveWires wires)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(sessions);
        ArgumentNullException.ThrowIfNull(encoders);
        ArgumentNullException.ThrowIfNull(onAir);
        ArgumentNullException.ThrowIfNull(departures);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(running);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(wires);

        if (!context.WebSockets.IsWebSocketRequest)
        {
            await RefuseAsync(
                context,
                StatusCodes.Status400BadRequest,
                "This surface is a WebSocket and is reached by asking to upgrade to one.");

            return;
        }

        if (RequestOrigin.NamesSomewhereElse(context.Request))
        {
            await RefuseAsync(
                context,
                StatusCodes.Status403Forbidden,
                "A wire is opened only from a page this app served.");

            return;
        }

        if (LiveWireRequest.KeyOf(context.Request.Query) is not { } asked)
        {
            await RefuseAsync(context, StatusCodes.Status400BadRequest, LiveWireRequest.TheKeyThereIs);

            return;
        }

        if (!(await encoders.FormatsAsync(context.RequestAborted)).Contains(asked.Format))
        {
            await RefuseAsync(context, StatusCodes.Status400BadRequest, AskedFormat.NotTranscodedHere(asked.Format));

            return;
        }

        Subject? viewer = SessionClaims.SubjectOf(context.User);

        SessionId? letGoOnTheDriver = LiveWireRequest.ReplacedOf(context.Request.Query) is { } replaced
            ? await wires.ReplaceAsync(
                replaced,
                viewer,
                new LiveChannelKey(asked.Network, asked.Service),
                sessions,
                context.RequestAborted)
            : null;

        LiveWireId? wire = LiveWireRequest.WireOf(context.Request.Query);

        using LiveWires.Held held = wires.Hold(wire, viewer, context.RequestAborted);

        if (await SeatedAsync(context, sessions, onAir, asked, held, letGoOnTheDriver) is not { } seated)
        {
            wires.ReplacedBeforeSeated(wire, asked);

            return;
        }

        (LiveSessionKey key, LiveJoin join) = seated;

        if (join.Viewing is not { } viewing)
        {
            using WebSocket refusing = await context.WebSockets.AcceptWebSocketAsync();

            await new LiveWireSocket(refusing, settings).RefuseAsync(join, context.RequestAborted);

            return;
        }

        await using (viewing)
        {
            using WebSocket socket = await context.WebSockets.AcceptWebSocketAsync();

            long opened = clock.GetTimestamp();
            LiveDeparture departure = LiveDeparture.SourceBroke;
            Exception? failure = null;

            try
            {
                departure = await new LiveWireSocket(
                    socket,
                    settings,
                    viewing.Startup,
                    viewing.Ending,
                    clock).CarryAsync(viewing.Frames, running.ApplicationStopping, held.Token);
            }
            catch (Exception failed) when (failed is not OperationCanceledException)
            {
                failure = failed;
            }
            finally
            {
                departures.Note(key, departure, clock.GetElapsedTime(opened), failure);
            }
        }
    }

    private static async Task<(LiveSessionKey Key, LiveJoin Join)?> SeatedAsync(
        HttpContext context,
        ILiveSessionManager sessions,
        ISoundOnAir onAir,
        LiveSessionKey asked,
        LiveWires.Held held,
        SessionId? replacing)
    {
        try
        {
            return await LiveSeating.JoinAsync(sessions, onAir, asked, held.Seated, replacing, held.Token);
        }
        catch (OperationCanceledException) when (held.Replaced && !context.RequestAborted.IsCancellationRequested)
        {
            await RefuseAsync(
                context,
                StatusCodes.Status409Conflict,
                "Another wire took the place of this one before it was seated.");

            return null;
        }
    }

    private static Task RefuseAsync(HttpContext context, int status, string message)
    {
        context.Response.StatusCode = status;

        return context.Response.WriteAsJsonAsync(BaseResponder<string>.Error(message));
    }
}
