using System.Threading.Channels;

using Carina.Domain.Streaming;

using Microsoft.Extensions.Logging;

namespace Carina.Infrastructure.Streaming;

internal sealed class LiveHlsRendition(
    HlsHolding holding,
    ILiveViewing seat,
    LiveSessionKey watched,
    HlsSettings settings,
    TimeProvider clock,
    ILogger logger,
    Action<HlsRendition> lapsed)
    : HlsRendition(holding, watched.Profile, new HlsSegmenter(settings), settings, clock, logger, lapsed)
{
    protected override string WhenItFails => "A live playlist on {Key} failed";

    protected override object Watched => watched.ToString();

    protected override async Task ReadAsync()
    {
        ChannelReader<LiveFrame> frames = seat.Frames;
        HlsEnding ending = HlsEnding.CalledOff;

        try
        {
            while (await frames.WaitToReadAsync(Stopping))
            {
                Cut(frames);
            }

            ending = HlsEnding.SourceEnded;
        }
        catch (OperationCanceledException) when (Stopping.IsCancellationRequested)
        {
        }
        catch (LiveSourceBrokeException)
        {
            ending = HlsEnding.Broke;
        }
        finally
        {
            lock (Gate)
            {
                Segmenter.End();
            }

            SayTheEndCame();
            await seat.DisposeAsync();
        }

        Logger.Log(
            ending is HlsEnding.Broke ? LogLevel.Warning : LogLevel.Information,
            "A live playlist on {Key} ended as {Ending} after {Seconds} second(s).",
            watched.ToString(),
            ending,
            SecondsHeld);
    }

    protected override void TellNothingCameInTime(double seconds)
        => Logger.LogWarning(
            "A live playlist on {Key} had no segment within {Seconds} second(s) of being asked for",
            watched.ToString(),
            seconds);

    private void Cut(ChannelReader<LiveFrame> frames)
    {
        lock (Gate)
        {
            while (frames.TryRead(out LiveFrame? frame))
            {
                Segmenter.Take(frame);
            }
        }

        SayWhetherASegmentIsCut();
    }
}
