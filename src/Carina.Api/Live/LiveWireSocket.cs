using System.Net.WebSockets;
using System.Threading.Channels;

using Carina.Domain.Streaming;
using Carina.Infrastructure.Streaming;

namespace Carina.Api.Live;

public sealed class LiveWireSocket(
    WebSocket socket,
    LiveWireSettings settings,
    ILiveStartup? startup = null,
    ILiveEnding? ending = null,
    TimeProvider? time = null)
{
    private static readonly TimeSpan GoodbyePatience = TimeSpan.FromSeconds(2);

    private static readonly Task Never = new TaskCompletionSource().Task;

    private readonly TimeProvider clock = time ?? TimeProvider.System;

    private LiveStartup? said;

    public async Task<LiveDeparture> CarryAsync(
        ChannelReader<LiveFrame> frames,
        CancellationToken stopping,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(frames);

        using CancellationTokenSource leash =
            CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, stopping);

        Task<LiveDeparture> listening = ListenAsync(leash.Token);
        Task<LiveDeparture> carrying = CarryOnAsync(frames, leash.Token);

        Task<LiveDeparture> firstDone = await Task.WhenAny(listening, carrying);

        if (firstDone.IsFaulted)
        {
            await Task.WhenAll(firstDone, PartAfterAFailureAsync(firstDone == carrying, listening, carrying, leash));
        }

        LiveDeparture departure = stopping.IsCancellationRequested
            ? LiveDeparture.ServerStopping
            : await firstDone;

        if (firstDone == carrying)
        {
            await GoodbyeAsync(departure, listening);
            await leash.CancelAsync();
            await SwallowAsync(listening);
        }
        else
        {
            await leash.CancelAsync();
            await SwallowAsync(carrying);
            await GoodbyeAsync(departure, null);
        }

        return departure;
    }

    private async Task PartAfterAFailureAsync(
        bool theSendingFailed,
        Task<LiveDeparture> listening,
        Task<LiveDeparture> carrying,
        CancellationTokenSource leash)
    {
        try
        {
            if (theSendingFailed)
            {
                await SayWhyItEndedIfItCanAsync(LiveDeparture.SourceBroke, leash.Token);
                await GoodbyeAsync(LiveDeparture.SourceBroke, listening);
            }
        }
        finally
        {
            await leash.CancelAsync();
            await SwallowAsync(theSendingFailed ? listening : carrying);
            socket.Abort();
        }
    }

    public async Task RefuseAsync(LiveJoin refused, CancellationToken cancellationToken)
    {
        LiveRefusalReport report = LiveRefusalReport.Of(refused);

        using CancellationTokenSource patience = new(GoodbyePatience);
        using CancellationTokenSource leash =
            CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, patience.Token);

        try
        {
            await socket.SendAsync(
                new LiveFrame(LiveChannel.Control, LivePts.Start, report.ToPayload()).ToArray(),
                WebSocketMessageType.Binary,
                true,
                leash.Token);

            await socket.CloseOutputAsync(
                LiveRefusalClosures.Status(report.Refusal),
                LiveRefusalClosures.Because(report.Refusal),
                leash.Token);

            byte[] heard = new byte[LiveFrame.HeaderLength + settings.LargestFrameFromAViewer + 1];

            while ((await socket.ReceiveAsync(new ArraySegment<byte>(heard), leash.Token)).MessageType
                   is not WebSocketMessageType.Close)
            {
            }
        }
        catch (Exception gone) when (TheWireIsGone(gone))
        {
            socket.Abort();
        }
    }

    private bool TheWireIsGone(Exception gone)
        => gone is OperationCanceledException or WebSocketException or IOException or ObjectDisposedException
           || (gone is InvalidOperationException && socket.State is not WebSocketState.Open);

    private async Task SwallowAsync(Task running)
    {
        try
        {
            await running;
        }
        catch (Exception gone) when (TheWireIsGone(gone))
        {
        }
    }

    private async Task<LiveDeparture> ListenAsync(CancellationToken cancellationToken)
    {
        byte[] heard = new byte[LiveFrame.HeaderLength + settings.LargestFrameFromAViewer + 1];

        while (true)
        {
            if (await HeardAsync(heard, cancellationToken) is not { } said)
            {
                return LiveDeparture.ViewerLeft;
            }

            if (Understood(said, heard) is { } departure)
            {
                return departure;
            }
        }
    }

    private async Task<WebSocketReceiveResult?> HeardAsync(byte[] heard, CancellationToken cancellationToken)
    {
        try
        {
            return await socket.ReceiveAsync(new ArraySegment<byte>(heard), cancellationToken);
        }
        catch (Exception gone) when (TheWireIsGone(gone))
        {
            return null;
        }
    }

    private LiveDeparture? Understood(WebSocketReceiveResult said, ReadOnlySpan<byte> heard)
    {
        if (said.MessageType is WebSocketMessageType.Close)
        {
            return LiveDeparture.ViewerLeft;
        }

        if (!said.EndOfMessage || said.Count > LiveFrame.HeaderLength + settings.LargestFrameFromAViewer)
        {
            return LiveDeparture.SaidMoreThanTheWireTakes;
        }

        if (said.MessageType is not WebSocketMessageType.Binary)
        {
            return LiveDeparture.SaidSomethingUnknown;
        }

        if (LiveFrame.Read(heard[..said.Count]).Frame is not { Channel: LiveChannel.Control } frame)
        {
            return LiveDeparture.SaidSomethingUnknown;
        }

        return LiveControls.SaidByAViewer(frame.Payload.Span) switch
        {
            LiveControl.Leaving => LiveDeparture.ViewerLeft,
            LiveControl.Pong => null,
            _ => LiveDeparture.SaidSomethingUnknown,
        };
    }

    private async Task<LiveDeparture> CarryOnAsync(
        ChannelReader<LiveFrame> frames,
        CancellationToken cancellationToken)
    {
        try
        {
            return await RelayAsync(frames, cancellationToken);
        }
        catch (ViewerTooSlow)
        {
            return LiveDeparture.ViewerStoppedReading;
        }
        catch (OperationCanceledException)
        {
            return cancellationToken.IsCancellationRequested
                ? LiveDeparture.ViewerLeft
                : LiveDeparture.ViewerStoppedReading;
        }
        catch (Exception gone) when (gone is WebSocketException or IOException)
        {
            return LiveDeparture.ViewerStoppedReading;
        }
        catch (LiveSourceBrokeException)
        {
            await SayWhyItEndedIfItCanAsync(LiveDeparture.SourceBroke, cancellationToken);

            return LiveDeparture.SourceBroke;
        }
    }

    private async Task<LiveDeparture> RelayAsync(
        ChannelReader<LiveFrame> frames,
        CancellationToken cancellationToken)
    {
        Task advanced = startup?.Advanced ?? Never;

        await SayWhereWeAreAsync(cancellationToken);

        Task<bool> waiting = frames.WaitToReadAsync(cancellationToken).AsTask();
        int quiets = 0;

        while (true)
        {
            switch (await FirstOfAsync(waiting, advanced, settings.BetweenPings, clock, cancellationToken))
            {
                case Woken.ByProgress:
                    quiets = 0;
                    advanced = startup!.Advanced;
                    await SayWhatMovedAsync(cancellationToken);

                    continue;
                case Woken.ByQuiet:
                    cancellationToken.ThrowIfCancellationRequested();

                    if (++quiets > settings.QuietsBeforeTheCeiling)
                    {
                        await SayWhyItEndedAsync(LiveDeparture.SourceWentQuiet, cancellationToken);

                        return LiveDeparture.SourceWentQuiet;
                    }

                    if (!await SayWhereWeAreAsync(cancellationToken))
                    {
                        await SendAsync(LiveControls.Frame(LiveControl.Ping), cancellationToken);
                    }

                    continue;
                default:
                    quiets = 0;
                    break;
            }

            if (!await waiting)
            {
                await SayWhyItEndedAsync(LiveDeparture.SourceEnded, cancellationToken);

                return LiveDeparture.SourceEnded;
            }

            while (frames.TryRead(out LiveFrame? frame))
            {
                await SendAsync(frame, cancellationToken);
            }

            waiting = frames.WaitToReadAsync(cancellationToken).AsTask();
        }
    }

    private async Task SayWhyItEndedIfItCanAsync(LiveDeparture departure, CancellationToken cancellationToken)
    {
        try
        {
            await SayWhyItEndedAsync(departure, cancellationToken);
        }
        catch (Exception gone) when (TheWireIsGone(gone) || gone is ViewerTooSlow)
        {
        }
    }

    private async Task SayWhyItEndedAsync(LiveDeparture departure, CancellationToken cancellationToken)
    {
        if ((ending?.Current?.Why ?? LiveDepartures.Ending(departure)) is not { } why)
        {
            return;
        }

        await SendAsync(
            new LiveFrame(LiveChannel.Control, LivePts.Start, LiveEndingReport.Of(why).ToPayload()),
            cancellationToken);
    }

    private async Task<bool> SayWhereWeAreAsync(CancellationToken cancellationToken)
    {
        if (startup?.Current is not { InProgress: true } where)
        {
            return false;
        }

        await TellAsync(where, cancellationToken);

        return true;
    }

    private async Task SayWhatMovedAsync(CancellationToken cancellationToken)
    {
        if (startup?.Current is not { } where || ReferenceEquals(where, said))
        {
            return;
        }

        await TellAsync(where, cancellationToken);
    }

    private async Task TellAsync(LiveStartup where, CancellationToken cancellationToken)
    {
        said = where;

        await SendAsync(
            new LiveFrame(LiveChannel.Control, LivePts.Start, where.ToProgressPayload()),
            cancellationToken);
    }

    private static async Task<Woken> FirstOfAsync(
        Task<bool> waiting,
        Task advanced,
        TimeSpan quiet,
        TimeProvider clock,
        CancellationToken cancellationToken)
    {
        using CancellationTokenSource tick = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        Task quiets = Task.Delay(quiet, clock, tick.Token);
        Task first = await Task.WhenAny(waiting, advanced, quiets);

        await tick.CancelAsync();

        if (first == waiting)
        {
            return Woken.ByFrames;
        }

        return first == advanced ? Woken.ByProgress : Woken.ByQuiet;
    }

    private async Task SendAsync(LiveFrame frame, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        Task sending = socket.SendAsync(frame.ToArray(), WebSocketMessageType.Binary, true, cancellationToken);

        using CancellationTokenSource ticking = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        Task waited = Task.Delay(settings.WritePatience, clock, ticking.Token);

        if (await Task.WhenAny(sending, waited) == waited)
        {
            Forget(sending);

            cancellationToken.ThrowIfCancellationRequested();

            throw new ViewerTooSlow();
        }

        await ticking.CancelAsync();
        await sending;
    }

    private static void Forget(Task sending)
        => _ = sending.ContinueWith(
            static settled => settled.Exception,
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);

    private async Task GoodbyeAsync(LiveDeparture departure, Task<LiveDeparture>? drain)
    {
        if (departure is LiveDeparture.ViewerStoppedReading)
        {
            socket.Abort();

            return;
        }

        using CancellationTokenSource patience = new(GoodbyePatience);

        try
        {
            await socket.CloseOutputAsync(
                LiveDepartures.Status(departure),
                LiveDepartures.Because(departure),
                patience.Token);

            if (drain is not null)
            {
                await drain.WaitAsync(patience.Token);
            }
        }
        catch (Exception gone) when (TheWireIsGone(gone))
        {
            socket.Abort();
        }
    }

    private enum Woken
    {
        ByFrames,

        ByProgress,

        ByQuiet,
    }

    private sealed class ViewerTooSlow : Exception;
}
