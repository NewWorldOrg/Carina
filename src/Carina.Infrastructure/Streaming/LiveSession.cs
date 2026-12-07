using System.Buffers;
using System.Threading.Channels;

using Carina.Domain.Streaming;
using Carina.Infrastructure.DataBroadcast;
using Carina.Infrastructure.Hosting;

using Microsoft.Extensions.Logging;

using Puppis.Contracts;

namespace Carina.Infrastructure.Streaming;

internal sealed class LiveSession
{
    private readonly Lock gate = new();

    private readonly LiveFanout fanout;

    private readonly LiveSessionSettings settings;

    private readonly LiveTranscodeSettings transcoding;

    private readonly LiveReception reception;

    private readonly ILiveTranscoderFactory transcoders;

    private readonly TimeProvider clock;

    private readonly ILogger logger;

    private readonly Action<LiveSession> forget;

    private readonly CancellationTokenSource stopping = new();

    private readonly TaskCompletionSource<LiveJoin?> raised = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private readonly TaskCompletionSource released = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private readonly LiveStartupRecord startup;

    private readonly LiveEndingRecord ending = new();

    private LiveSeat? seat;

    private ILiveTranscoder? transcoder;

    private CaptionOutlet captions;

    private LiveProbe probe = LiveProbe.Brief;

    private bool probedAgain;

    private DataBroadcastSession? dataBroadcast;

    private Task<LiveFragmentFault?>? carrying;

    private Task? captioning;

    private ITimer? linger;

    private TimeSpan? probed;

    private TimeSpan? stillSent;

    private int expected;

    private bool closed;

    private bool turnedAway;

    private bool waitedTooLong;

    private LiveJoin? restartRefused;

    internal LiveSession(
        LiveSessionKey key,
        LiveFanoutSettings fanouts,
        LiveSessionSettings settings,
        LiveTranscodeSettings transcoding,
        LiveReception reception,
        ILiveTranscoderFactory transcoders,
        TimeProvider clock,
        ILogger logger,
        Action<LiveSession> forget)
    {
        Key = key;
        startup = new LiveStartupRecord(clock);
        fanout = new LiveFanout(fanouts, startup, ending);
        this.settings = settings;
        this.transcoding = transcoding;
        this.reception = reception;
        this.transcoders = transcoders;
        this.clock = clock;
        this.logger = logger;
        this.forget = forget;
    }

    public LiveSessionKey Key { get; }

    internal LiveReception Reception => reception;

    public Task Life { get; private set; } = Task.CompletedTask;

    internal Task Released => released.Task;

    public int Viewers => fanout.Viewers;

    public long Dropped => fanout.Dropped;

    public int Queued => fanout.Queued;

    public IReadOnlyList<LiveBacklog> Watching => fanout.Watching;

    public SessionId? Supply => reception.Supply;

    public ILiveStartup Startup => startup;

    public ILiveEnding Ending => ending;

    internal bool NobodyIsWatching
    {
        get
        {
            lock (gate)
            {
                return expected is 0;
            }
        }
    }

    internal void Start()
    {
        Task living = LiveAsync();

        Life = BackgroundWork.Start(
            logger,
            stopping.Token,
            () => living,
            "A live session on {Key} failed while it was being taken down",
            Key.ToString());
    }

    internal bool Expect()
    {
        lock (gate)
        {
            if (closed)
            {
                return false;
            }

            expected++;
            linger?.Dispose();
            linger = null;

            return true;
        }
    }

    internal async Task<LiveJoin?> JoinAsync(CancellationToken cancellationToken)
    {
        try
        {
            if (await RaisedAsync(cancellationToken) is { } refused)
            {
                Left();

                return refused;
            }

            if (await fanout.JoinAsync(cancellationToken) is not { } viewing)
            {
                Left();

                return null;
            }

            return LiveJoin.Joined(new Seat(viewing, Left));
        }
        catch (Exception)
        {
            Left();

            throw;
        }
    }

    private async Task<LiveJoin?> RaisedAsync(CancellationToken cancellationToken)
    {
        using CancellationTokenSource deadline = new(settings.LongestRaise, clock);
        using CancellationTokenSource leash =
            CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, deadline.Token);

        try
        {
            return await raised.Task.WaitAsync(leash.Token);
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested)
        {
            LiveJoin gaveUp = GaveUp($"nothing was ready to watch within {settings.LongestRaise}.");
            bool first;

            lock (gate)
            {
                first = !waitedTooLong;
                waitedTooLong = true;
            }

            Close();

            if (first)
            {
                TellItWasRefused(gaveUp);
            }

            return gaveUp;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return GaveUp("this session was closed before it was ever raised.");
        }
    }

    private LiveJoin GaveUp(string note)
        => startup.Current is { } where && where.Reached(LiveStartupSegment.TunerSecured)
            ? LiveJoin.Refused(LiveRefusal.TranscoderWouldNotStart, $"the tuner was secured and {note}")
            : LiveJoin.Refused(LiveRefusal.DriverUnavailable, $"no transport stream was opened and {note}");

    internal void Close()
    {
        lock (gate)
        {
            Closing();
        }

        LetGo();
    }

    internal bool CloseIfNobodyIsWatching()
    {
        lock (gate)
        {
            if (expected > 0 || closed)
            {
                return false;
            }

            Closing();
        }

        LetGo();

        return true;
    }

    private void Closing()
    {
        closed = true;
        linger?.Dispose();
        linger = null;
    }

    private void LetGo()
    {
        forget(this);
        stopping.Cancel();
    }

    private void Published(LiveFrame frame)
    {
        switch (frame.Channel)
        {
            case LiveChannel.PictureHeader:
                startup.Reach(LiveStartupSegment.InitReached);
                break;
            case LiveChannel.Picture when startup.Current?.Reached(LiveStartupSegment.FirstPicture) is not true:
                startup.Reach(LiveStartupSegment.FirstPicture);
                TellHowItStarted();
                break;
            default:
                break;
        }
    }

    private void TellHowItStarted()
    {
        LiveStartup? reached = startup.Current;
        TimeSpan? inputProbed;
        TimeSpan? stillShown;
        bool again;
        LiveEncoder? encoder;

        lock (gate)
        {
            inputProbed = probed;
            stillShown = stillSent;
            again = probedAgain;
            encoder = transcoder?.Encoder.Encoder;
        }

        logger.LogInformation(
            "A live session on {Key} showed its first picture, driver session {SessionId}, encoder {Encoder}. "
            + "Milliseconds into the session: tuner secured {TunerSecuredMs}, "
            + "channel locked {ChannelLockedMs}, transcoder started {TranscoderStartedMs}, input probed {InputProbedMs}, "
            + "still sent {StillSentMs}, first header {FirstHeaderMs}, first fragment {FirstFragmentMs}; probed again {ProbedAgain}.",
            Key.ToString(),
            reception.Supply?.Value,
            encoder,
            Milliseconds(reached?.At(LiveStartupSegment.TunerSecured)),
            Milliseconds(reached?.At(LiveStartupSegment.ChannelLocked)),
            Milliseconds(reached?.At(LiveStartupSegment.TranscoderStarted)),
            Milliseconds(inputProbed),
            Milliseconds(stillShown),
            Milliseconds(reached?.At(LiveStartupSegment.InitReached)),
            Milliseconds(reached?.At(LiveStartupSegment.FirstPicture)),
            again);
    }

    private static long? Milliseconds(TimeSpan? elapsed)
        => elapsed is { } reached ? (long)Math.Round(reached.TotalMilliseconds) : null;

    private void WatchForTheProbe(ILiveTranscoder running)
        => running.Probed.ContinueWith(
            static (_, state) => ((LiveSession)state!).Probed(),
            this,
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnRanToCompletion | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);

    private void WatchForTheStill(ILiveTranscoder running)
        => running.Still.ContinueWith(
            made => Show(running, made.Result),
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnRanToCompletion | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);

    private void Show(ILiveTranscoder running, LiveStill made)
    {
        if (Shown(running, made) is { } missing)
        {
            logger.LogInformation("A live session on {Key} showed no still of its first picture: {StillMissing}", Key.ToString(), missing);
        }
    }

    private string? Shown(ILiveTranscoder running, LiveStill made)
    {
        lock (gate)
        {
            if (!ReferenceEquals(transcoder, running))
            {
                return null;
            }

            if (made.Frame is not { } still)
            {
                return made.Note;
            }

            if (!fanout.PublishStill(still))
            {
                return "the picture was already moving when the still was made.";
            }

            stillSent = startup.Elapsed;

            return null;
        }
    }

    private void Probed()
    {
        TimeSpan now = startup.Elapsed;

        lock (gate)
        {
            probed = now;
        }
    }

    private static async Task QuietlyAsync(Task task)
    {
        try
        {
            await task;
        }
        catch (Exception gone) when (gone is IOException or ObjectDisposedException or OperationCanceledException)
        {
            return;
        }
    }

    private void Left()
    {
        lock (gate)
        {
            expected--;

            if (expected > 0 || closed)
            {
                return;
            }

            linger?.Dispose();
            linger = clock.CreateTimer(_ => LingerOver(), null, settings.Linger, Timeout.InfiniteTimeSpan);
        }
    }

    private void LingerOver() => CloseIfNobodyIsWatching();

    private async Task LiveAsync()
    {
        UnaskedEnding? unasked = null;

        try
        {
            if (await RaiseAsync(stopping.Token) is { } refusal)
            {
                TurnAway(refusal);

                return;
            }

            raised.SetResult(null);

            unasked = await CarryAsync(stopping.Token);
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested)
        {
            raised.TrySetCanceled(stopping.Token);
        }
        catch (Exception failure)
        {
            unasked = Failed(failure);
        }
        finally
        {
            Close();
            await TearDownAsync(unasked);
        }
    }

    private void TurnAway(LiveJoin refusal)
    {
        bool secured = startup.Current?.Reached(LiveStartupSegment.TunerSecured) is true;

        lock (gate)
        {
            turnedAway = true;
        }

        Close();
        raised.SetResult(refusal);

        if (secured)
        {
            TellItWasRefused(refusal);
        }
    }

    private UnaskedEnding? Failed(Exception failure)
    {
        if (!raised.TrySetResult(GaveUp("the session failed while it was being raised.")))
        {
            return new UnaskedEnding(null, ending.Current, failure, null);
        }

        lock (gate)
        {
            turnedAway = true;
        }

        logger.LogError(failure, "A live session on {Key} failed while it was being raised", Key.ToString());

        return null;
    }

    private void TellItWasRefused(LiveJoin refusal)
        => logger.Log(
            refusal.Refusal is LiveRefusal.TooManyAlready ? LogLevel.Information : LogLevel.Warning,
            "A live session on {Key} was refused as {Refusal}: {Note}",
            Key.ToString(),
            refusal.Refusal,
            refusal.Note);

    private async Task<LiveJoin?> RaiseAsync(CancellationToken cancellationToken)
    {
        LiveSupplyStart opened = await reception.OpenAsync(cancellationToken);

        if (opened.Stream is null)
        {
            return LiveJoin.Refused(opened.Refusal!.Value, opened.Note, opened.Detail);
        }

        startup.Reach(LiveStartupSegment.TunerSecured);
        DataBroadcastSession? shown = reception.ShowDataBroadcastTo(fanout);

        lock (gate)
        {
            dataBroadcast = shown;
        }

        return await StartTranscodingAsync(
            reception.CaptionsMissing ? CaptionOutlet.None : CaptionOutlet.Drawn,
            cancellationToken);
    }

    private async Task<LiveJoin?> StartTranscodingAsync(CaptionOutlet asked, CancellationToken cancellationToken)
    {
        bool fromTheFirstByte = reception.ReadsFromTheFirstByte;
        LiveProbe looking;

        lock (gate)
        {
            looking = fromTheFirstByte && !probedAgain ? LiveProbe.Brief : LiveProbe.Thorough;
        }

        LiveTranscoderStart started = await transcoders.StartAsync(
            Key.Service,
            Key.Profile,
            Key.Format,
            Key.Placement,
            StreamAttributes.SafeSide,
            asked,
            looking,
            cancellationToken);

        if (started.Transcoder is not { } running)
        {
            return started.Ceiling is { } full
                ? LiveJoin.Refused(full)
                : LiveJoin.Refused(LiveRefusal.TranscoderWouldNotStart, started.Note);
        }

        lock (gate)
        {
            transcoder = running;
            captions = asked;
            probe = looking;
            seat = reception.Take(running.Input, () => startup.Reach(LiveStartupSegment.ChannelLocked), ending.Note);
        }

        WatchForTheProbe(running);
        WatchForTheStill(running);
        startup.Reach(LiveStartupSegment.TranscoderStarted);

        return null;
    }

    private async Task<Stream?> OutputOrRestartAsync(CancellationToken cancellationToken)
    {
        ILiveTranscoder running;
        CaptionOutlet asked;
        LiveProbe looked;

        lock (gate)
        {
            running = transcoder!;
            asked = captions;
            looked = probe;
        }

        ReadOnlyMemory<byte> first = await FirstBytesAsync(running, cancellationToken);

        if (!first.IsEmpty || (asked is CaptionOutlet.None && looked is LiveProbe.Thorough))
        {
            return new FirstBytesThenTheRest(first, running.Output);
        }

        TranscoderExit exit = await running.Completion;

        if (Retry.After(exit.Note, asked, looked) is not { } again)
        {
            return new FirstBytesThenTheRest(first, running.Output);
        }

        TellOfTheRetry(again, looked);
        await LetGoOfTranscoderAsync();

        if (await StartTranscodingAsync(again.Captions, cancellationToken) is { } refused)
        {
            lock (gate)
            {
                restartRefused = refused;
            }

            return null;
        }

        return await OutputOrRestartAsync(cancellationToken);
    }

    private void TellOfTheRetry(Retry again, LiveProbe looked)
    {
        if (!again.LooksFurther)
        {
            reception.MissCaptions();

            return;
        }

        lock (gate)
        {
            probedAgain = true;
        }

        logger.LogInformation(
            "A live session on {Key} found too little of its service in the first {ProbedBytes} bytes of its input "
            + "and is transcoded again reading {ProbedAgainBytes} bytes before decoding.",
            Key.ToString(),
            FfmpegLiveInvocation.ProbedBytes(looked),
            FfmpegLiveInvocation.ProbedBytes(LiveProbe.Thorough));
    }

    private static async Task<ReadOnlyMemory<byte>> FirstBytesAsync(ILiveTranscoder running, CancellationToken cancellationToken)
    {
        byte[] mouthful = new byte[LiveFeed.Mouthful];

        try
        {
            int read = await running.Output.ReadAsync(mouthful, cancellationToken);

            return mouthful.AsMemory(0, read);
        }
        catch (Exception gone) when (gone is IOException or ObjectDisposedException)
        {
            return ReadOnlyMemory<byte>.Empty;
        }
    }

    private async Task LetGoOfTranscoderAsync()
    {
        ILiveTranscoder? running;
        LiveSeat? given;

        lock (gate)
        {
            running = transcoder;
            given = seat;
            transcoder = null;
            seat = null;
        }

        await LeftTheReadingAsync(given);

        if (running is not null)
        {
            await running.DisposeAsync();
        }
    }

    private async Task LeftTheReadingAsync(LiveSeat? given)
    {
        if (given is null)
        {
            return;
        }

        Task ended = reception.Drop(given).ContinueWith(
            static (writing, state) => ((LiveSession)state!).TellIfTheWritingFailed(writing),
            this,
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
        using CancellationTokenSource deadline = new(transcoding.StopGrace, clock);

        try
        {
            await ended.WaitAsync(deadline.Token);
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested)
        {
            return;
        }
    }

    private void TellIfTheWritingFailed(Task writing)
    {
        if (writing.Exception is { } failure)
        {
            logger.LogWarning(
                failure.GetBaseException(),
                "Writing into the transcoder of the live session on {Key} failed while it was being taken down",
                Key.ToString());
        }
    }

    private static async Task CaptionAsync(ChannelReader<LiveFrame> drawn, LiveFanout into, CancellationToken cancellationToken)
    {
        try
        {
            while (await drawn.WaitToReadAsync(cancellationToken))
            {
                while (drawn.TryRead(out LiveFrame? frame))
                {
                    into.Publish(frame);
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task<UnaskedEnding?> CarryAsync(CancellationToken cancellationToken)
    {
        if (await OutputOrRestartAsync(cancellationToken) is not { } output)
        {
            return Unasked(Task.FromResult<LiveFragmentFault?>(null), cancellationToken);
        }

        ILiveTranscoder running;
        CaptionOutlet drawn;

        lock (gate)
        {
            running = transcoder!;
            drawn = captions;
        }

        if (drawn is CaptionOutlet.Drawn)
        {
            fanout.Publish(LiveCaptions.Canvas(StreamAttributes.SafeSide.Size));
        }

        Task<LiveFragmentFault?> carried = LiveFeed.CarryAsync(output, fanout, cancellationToken, Published);
        Task captioned = CaptionAsync(running.Captions, fanout, cancellationToken);

        lock (gate)
        {
            carrying = carried;
            captioning = captioned;
        }

        TaskCompletionSource stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);

        using CancellationTokenRegistration whenStopped = cancellationToken.UnsafeRegister(_ => stopped.TrySetResult(), null);

        await Task.WhenAny(carried, stopped.Task);

        return carried.IsCompleted ? Unasked(carried, cancellationToken) : null;
    }

    private UnaskedEnding? Unasked(Task<LiveFragmentFault?> carried, CancellationToken cancellationToken)
    {
        LiveJoin? restart;

        lock (gate)
        {
            restart = restartRefused;
        }

        if (carried.IsFaulted)
        {
            return new UnaskedEnding(null, ending.Current, carried.Exception.GetBaseException(), restart);
        }

        return cancellationToken.IsCancellationRequested
            ? null
            : new UnaskedEnding(carried.IsCompletedSuccessfully ? carried.Result : null, ending.Current, null, restart);
    }

    private async Task TearDownAsync(UnaskedEnding? unasked)
    {
        ILiveTranscoder? running;
        LiveSeat? given;
        Task<LiveFragmentFault?>? carried;
        Task? captioned;

        lock (gate)
        {
            running = transcoder;
            given = seat;
            carried = carrying;
            captioned = captioning;
            transcoder = null;
            seat = null;
        }

        try
        {
            await LeftTheReadingAsync(given);
        }
        finally
        {
            LetGoOfTheReading();
        }

        try
        {
            await StopTranscodingAsync(running, carried, captioned, unasked?.Failure);
        }
        finally
        {
            fanout.End();
            TellIfTheCaptionsStopped(running);
            TellHowItEnded(unasked, running);
        }
    }

    private void TellIfTheCaptionsStopped(ILiveTranscoder? running)
    {
        if (running is ILiveCaptionDrawing { Drawing: { IsCompletedSuccessfully: true, Result: { } fault } })
        {
            logger.LogWarning(
                "The captions of the live session on {Key} stopped being drawn: {CaptionFault}",
                Key.ToString(),
                fault);
        }
    }

    private void TellHowItEnded(UnaskedEnding? unasked, ILiveTranscoder? running)
    {
        TranscoderExit? exit = running is { Completion.IsCompletedSuccessfully: true } ? running.Completion.Result : null;
        bool refused;

        lock (gate)
        {
            refused = turnedAway;
        }

        if (unasked is not null)
        {
            TellItEndedWithoutBeingStopped(unasked, exit);

            return;
        }

        if (refused)
        {
            return;
        }

        if (startup.Current?.Reached(LiveStartupSegment.FirstPicture) is true)
        {
            logger.LogInformation(
                "A live session on {Key} closed after {Seconds} second(s), driver session {SessionId}",
                Key.ToString(),
                Seconds(startup.Elapsed),
                reception.Supply?.Value);

            return;
        }

        logger.LogInformation(
            "A live session on {Key} was closed after {Seconds} second(s) without ever showing a picture, "
            + "having reached {Segment}, driver session {SessionId}. Error lines the transcoder kept: {KeptErrorLines}",
            Key.ToString(),
            Seconds(startup.Elapsed),
            Furthest(),
            reception.Supply?.Value,
            KeptErrorLines.OnOneLine(exit?.Note));
    }

    private void TellItEndedWithoutBeingStopped(UnaskedEnding unasked, TranscoderExit? exit)
        => logger.Log(
            LevelOf(unasked, exit),
            unasked.Failure,
            "A live session on {Key} ended without being stopped after {Seconds} second(s), driver session {SessionId}. "
            + "Transcoder exit code {ExitCode}, supply ending {SupplyEnding} ({SupplyNote}), fragment fault {FragmentFault}, "
            + "restart refused as {RestartRefusal} ({RestartNote}), first picture shown {FirstPictureShown}. "
            + "Error lines the transcoder kept: {KeptErrorLines}",
            Key.ToString(),
            Seconds(startup.Elapsed),
            reception.Supply?.Value,
            exit?.ExitCode,
            unasked.Supply?.Why,
            unasked.Supply?.Note,
            unasked.Fault,
            unasked.Restart?.Refusal,
            unasked.Restart?.Note,
            startup.Current?.Reached(LiveStartupSegment.FirstPicture) is true,
            KeptErrorLines.OnOneLine(exit?.Note));

    private static LogLevel LevelOf(UnaskedEnding unasked, TranscoderExit? exit)
    {
        if (unasked.Failure is not null)
        {
            return LogLevel.Error;
        }

        if (unasked.Supply is { Why: not LiveSupplyEnd.LetGo } supplied)
        {
            return supplied.Why is LiveSupplyEnd.TranscoderFellBehind ? LogLevel.Warning : LogLevel.Information;
        }

        if (unasked.Restart is not null)
        {
            return LogLevel.Warning;
        }

        return unasked.Fault is not null || exit?.ExitCode is not (null or 0) ? LogLevel.Error : LogLevel.Warning;
    }

    private static double Seconds(TimeSpan elapsed) => Math.Round(elapsed.TotalSeconds, 1);

    private LiveStartupSegment? Furthest()
    {
        LiveStartup? reached = startup.Current;

        return LiveStartupSegments.InOrder
            .Where(segment => reached?.Reached(segment) is true)
            .Select(segment => (LiveStartupSegment?)segment)
            .LastOrDefault();
    }

    private void LetGoOfTheReading()
    {
        try
        {
            StopShowingTheDataBroadcast();
            reception.Detach();
        }
        finally
        {
            released.TrySetResult();
        }
    }

    private void StopShowingTheDataBroadcast()
    {
        DataBroadcastSession? shown;

        lock (gate)
        {
            shown = dataBroadcast;
            dataBroadcast = null;
        }

        shown?.StopShowing(fanout);
    }

    private async Task StopTranscodingAsync(
        ILiveTranscoder? running,
        Task<LiveFragmentFault?>? carried,
        Task? captioned,
        Exception? alreadyTold)
    {
        if (running is null)
        {
            return;
        }

        Stream output = running.Output;
        Task disposing = running.DisposeAsync().AsTask();

        try
        {
            await QuietlyAsync(Untold(carried, alreadyTold));
            await QuietlyAsync(captioned ?? Task.CompletedTask);
        }
        finally
        {
            await DrainAsync(output, transcoding.StopGrace, clock);
            await disposing;
        }
    }

    private static Task Untold(Task? carried, Exception? alreadyTold)
    {
        if (carried is null)
        {
            return Task.CompletedTask;
        }

        bool told = carried.IsFaulted && ReferenceEquals(carried.Exception!.GetBaseException(), alreadyTold);

        return told ? Task.CompletedTask : carried;
    }

    private static async Task DrainAsync(Stream from, TimeSpan grace, TimeProvider clock)
    {
        using CancellationTokenSource deadline = new(grace, clock);

        try
        {
            await EmptiedAsync(from).WaitAsync(deadline.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
    }

    private static async Task EmptiedAsync(Stream from)
    {
        byte[] mouthful = ArrayPool<byte>.Shared.Rent(LiveFeed.Mouthful);

        try
        {
            while (await from.ReadAsync(mouthful, CancellationToken.None) > 0)
            {
            }
        }
        catch (Exception gone) when (gone is IOException or ObjectDisposedException or OperationCanceledException)
        {
            return;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(mouthful);
        }
    }

    private sealed record UnaskedEnding(LiveFragmentFault? Fault, LiveSupplyEnding? Supply, Exception? Failure, LiveJoin? Restart);

    private sealed record Retry(CaptionOutlet Captions, bool LooksFurther)
    {
        internal static Retry? After(string note, CaptionOutlet asked, LiveProbe looked)
        {
            if (looked is LiveProbe.Brief && FfmpegComplaints.RefusedForWantOfAStream(note))
            {
                return new Retry(asked, true);
            }

            return asked is CaptionOutlet.Drawn && FfmpegComplaints.RefusedForWantOfACaptionStream(note)
                ? new Retry(CaptionOutlet.None, false)
                : null;
        }
    }

    private sealed class Seat(ILiveViewing viewing, Action left) : ILiveViewing
    {
        private bool letGo;

        public ChannelReader<LiveFrame> Frames => viewing.Frames;

        public LiveBacklog Backlog => viewing.Backlog;

        public ILiveStartup? Startup => viewing.Startup;

        public ILiveEnding? Ending => viewing.Ending;

        public async ValueTask DisposeAsync()
        {
            if (letGo)
            {
                return;
            }

            letGo = true;

            await viewing.DisposeAsync();

            left();
        }
    }
}
