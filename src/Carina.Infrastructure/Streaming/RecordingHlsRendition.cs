using Carina.Domain.Recordings;
using Carina.Domain.Streaming;

using Microsoft.Extensions.Logging;

namespace Carina.Infrastructure.Streaming;

internal sealed class RecordingHlsRendition(
    HlsHolding holding,
    IOnTheFlyViewing transcode,
    RecordingId recording,
    HlsSettings settings,
    TimeProvider clock,
    ILogger logger,
    Action<HlsRendition> lapsed)
    : HlsRendition(
        holding,
        transcode.Standing.Profile,
        new HlsSegmenter(settings, HlsPlaylistType.Event),
        settings,
        clock,
        logger,
        lapsed)
{
    private const int Mouthful = 64 * 1024;

    private readonly SemaphoreSlim asked = new(0);

    private long furthestAsked = -1;

    internal RecordingId Recording { get; } = recording;

    protected override string WhenItFails => "The playlist of recording {Recording} failed";

    protected override object Watched => Recording.Wire;

    public override ReadOnlyMemory<byte>? Segment(long number)
    {
        ReadOnlyMemory<byte>? found;
        bool further;

        lock (Gate)
        {
            found = Segmenter.Segment(number);
            further = found is not null && number > furthestAsked;

            if (further)
            {
                furthestAsked = number;
                Segmenter.ForgetBefore(number - Settings.SegmentsHeld);
            }
        }

        if (further)
        {
            asked.Release();
        }

        return found;
    }

    protected override async Task ReadAsync()
    {
        HlsEnding ending = HlsEnding.CalledOff;

        try
        {
            ending = await CutToTheEndAsync();
        }
        catch (OperationCanceledException) when (Stopping.IsCancellationRequested)
        {
        }
        catch (Exception gone) when (gone is IOException or ObjectDisposedException)
        {
            ending = HlsEnding.Broke;
        }
        finally
        {
            Settle(ending);
            SayTheEndCame();
            await transcode.DisposeAsync();
        }

        TellHowItEnded(ending);
    }

    protected override void TellNothingCameInTime(double seconds)
        => Logger.LogWarning(
            "The playlist of recording {Recording} had no segment within {Seconds} second(s) of being asked for",
            Recording.Wire,
            seconds);

    private void TellHowItEnded(HlsEnding ending)
    {
        TranscoderExit? exit = transcode.Completion.IsCompletedSuccessfully ? transcode.Completion.Result : null;

        if (ending is HlsEnding.Broke)
        {
            Logger.LogWarning(
                "Transcoding recording {Recording} for playback stopped part way with exit code {ExitCode}: {KeptErrorLines}",
                Recording.Wire,
                exit?.ExitCode,
                KeptErrorLines.OnOneLine(exit?.Note));

            return;
        }

        Logger.LogInformation(
            "Playing recording {Recording} by transcoding ended as {Ending} after {Seconds} second(s)",
            Recording.Wire,
            ending,
            SecondsHeld);
    }

    private async Task<HlsEnding> CutToTheEndAsync()
    {
        LiveFragmenter fragmenter = new(LiveTrack.Picture);
        LiveFrames frames = new();
        byte[] mouthful = new byte[Mouthful];

        while (true)
        {
            int read = await transcode.Output.ReadAsync(mouthful, Stopping);

            if (read is 0)
            {
                bool whole = !fragmenter.Ended().Broke && (await transcode.Completion.WaitAsync(Stopping)).RanToTheEnd;

                return whole ? HlsEnding.Whole : HlsEnding.Broke;
            }

            LiveFragmenting cut = fragmenter.Read(mouthful.AsSpan(0, read));

            foreach (LiveFragment fragment in cut.Fragments)
            {
                await RoomAsync();
                Take(frames.Of(fragment));
            }

            if (cut.Broke)
            {
                return HlsEnding.Broke;
            }
        }
    }

    private void Settle(HlsEnding ending)
    {
        if (ending is HlsEnding.Broke)
        {
            SayItBroke();

            return;
        }

        lock (Gate)
        {
            if (ending is HlsEnding.Whole)
            {
                Segmenter.Finish();
            }
            else
            {
                Segmenter.End();
            }
        }
    }

    private async Task RoomAsync()
    {
        while (Ahead() >= Settings.SegmentsAhead)
        {
            await asked.WaitAsync(Stopping);
        }
    }

    private long Ahead()
    {
        lock (Gate)
        {
            return Segmenter.Cut - 1 - furthestAsked;
        }
    }

    private void Take(LiveFrame frame)
    {
        lock (Gate)
        {
            Segmenter.Take(frame);
        }

        SayWhetherASegmentIsCut();
    }
}

internal enum HlsEnding
{
    CalledOff = 1,

    Whole = 2,

    Broke = 3,

    SourceEnded = 4,
}
