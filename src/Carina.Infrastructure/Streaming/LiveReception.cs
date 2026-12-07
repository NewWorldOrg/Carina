using System.Buffers;
using System.Threading.Channels;

using Carina.Domain.Channels;
using Carina.Domain.Streaming;
using Carina.Infrastructure.DataBroadcast;
using Carina.Infrastructure.Hosting;

using Microsoft.Extensions.Logging;

using Puppis.Contracts;

namespace Carina.Infrastructure.Streaming;

internal sealed class LiveReception
{
    private readonly Lock gate = new();

    private readonly NetworkId network;

    private readonly ServiceId service;

    private readonly ILiveSupply supply;

    private readonly LiveSessionSettings settings;

    private readonly TimeProvider clock;

    private readonly ILogger logger;

    private readonly Action<LiveReception> forget;

    private readonly CancellationTokenSource stopping = new();

    private readonly List<LiveSeat> seats = [];

    private Task<LiveSupplyStart>? opening;

    private Task carrying = Task.CompletedTask;

    private ILiveTransportStream? stream;

    private int attached;

    private bool closed;

    private bool captionsMissing;

    private bool fed;

    private long openedAt;

    private DataBroadcastSession? dataBroadcast;

    private LiveSeat? dataBroadcastSeat;

    internal LiveReception(
        NetworkId network,
        ServiceId service,
        ILiveSupply supply,
        LiveSessionSettings settings,
        TimeProvider clock,
        ILogger logger,
        Action<LiveReception> forget)
    {
        this.network = network;
        this.service = service;
        this.supply = supply;
        this.settings = settings;
        this.clock = clock;
        this.logger = logger;
        this.forget = forget;
    }

    internal NetworkId Network => network;

    internal ServiceId Service => service;

    internal Task Life { get; private set; } = Task.CompletedTask;

    internal Task Holding { get; private set; } = Task.CompletedTask;

    internal LiveSupplyEnding? Ending => stream?.Ending;

    internal bool IsClosed
    {
        get
        {
            lock (gate)
            {
                return closed;
            }
        }
    }

    internal SessionId? Supply
    {
        get
        {
            lock (gate)
            {
                return stream?.Supply;
            }
        }
    }

    internal bool ReadsFromTheFirstByte
    {
        get
        {
            lock (gate)
            {
                return !fed;
            }
        }
    }

    internal bool CaptionsMissing
    {
        get
        {
            lock (gate)
            {
                return captionsMissing;
            }
        }
    }

    internal void MissCaptions()
    {
        lock (gate)
        {
            captionsMissing = true;
        }
    }

    internal DataBroadcastSession? ShowDataBroadcastTo(LiveFanout fanout)
    {
        DataBroadcastSession shown;
        LiveSeat? stale = null;
        bool raised = false;

        lock (gate)
        {
            if (closed)
            {
                return null;
            }

            if (dataBroadcast is null || dataBroadcast.HasStopped)
            {
                stale = dataBroadcastSeat;
                dataBroadcast = new DataBroadcastSession(service, logger, DataBroadcastStopped);
                dataBroadcastSeat = null;
                raised = true;
            }

            shown = dataBroadcast;
        }

        if (stale is not null)
        {
            LetGoOfTheDataBroadcast(stale);
        }

        if (raised)
        {
            Seat(shown);
        }

        shown.Show(fanout);

        return shown;
    }

    internal bool Attach()
    {
        lock (gate)
        {
            if (closed)
            {
                return false;
            }

            attached++;

            return true;
        }
    }

    internal void Detach()
    {
        lock (gate)
        {
            attached--;

            if (attached > 0 || closed)
            {
                return;
            }

            closed = true;
        }

        LetGo();
    }

    internal Task<LiveSupplyStart> OpenAsync(CancellationToken cancellationToken)
        => Opening(null).WaitAsync(cancellationToken);

    internal void Open(SessionId? replacing) => Opening(replacing);

    private Task<LiveSupplyStart> Opening(SessionId? replacing)
    {
        lock (gate)
        {
            if (opening is null)
            {
                Task<LiveSupplyStart> raising = RaiseAsync(replacing);

                opening = raising;
                Life = BackgroundWork.Start(
                    logger,
                    stopping.Token,
                    () => LivedAsync(raising),
                    "Live reception of {Network}:{Service} failed",
                    network.Value,
                    service.Value);
            }

            return opening;
        }
    }

    internal LiveSeat Take(Stream into, TimeSpan patience)
        => Take(into, static () => { }, static _ => { }, patience, settings.MostBytesWaitingToBeFed);

    internal LiveSeat Take(
        Stream into,
        Action locked,
        Action<LiveSupplyEnding> ended)
        => Take(into, locked, ended, settings.LongestWaitToBeFed, settings.MostBytesWaitingToBeFed);

    internal Task Drop(LiveSeat seat)
    {
        lock (gate)
        {
            seats.Remove(seat);
        }

        seat.LetGo();

        return seat.Pumping;
    }

    internal void Close()
    {
        lock (gate)
        {
            if (closed)
            {
                return;
            }

            closed = true;
        }

        LetGo();
    }

    private void LetGo()
    {
        forget(this);
        stopping.Cancel();
    }

    private void Seat(DataBroadcastSession raised)
    {
        LiveSeat seat = Take(
            raised.Seat,
            static () => { },
            why => LeftBehindByTheDataBroadcast(raised, why),
            settings.LongestWaitToBeFed,
            settings.MostBytesWaitingToBeFed);
        bool stillShown;

        lock (gate)
        {
            stillShown = ReferenceEquals(dataBroadcast, raised);

            if (stillShown)
            {
                dataBroadcastSeat = seat;
            }
        }

        if (!stillShown)
        {
            LetGoOfTheDataBroadcast(seat);
        }

        BackgroundWork.Start(
            logger,
            seat.LetGoOf,
            () => seat.Pumping,
            "Writing what is received into the data broadcast of service {Service} failed",
            service.Value);
    }

    private void DataBroadcastStopped(DataBroadcastSession gone)
    {
        LiveSeat? seat = null;

        lock (gate)
        {
            if (ReferenceEquals(dataBroadcast, gone))
            {
                seat = dataBroadcastSeat;
                dataBroadcast = null;
                dataBroadcastSeat = null;
            }
        }

        if (seat is not null)
        {
            LetGoOfTheDataBroadcast(seat);
        }
    }

    private void LetGoOfTheDataBroadcast(LiveSeat seat)
    {
        Drop(seat);
        seat.NoMore();
    }

    private void LeftBehindByTheDataBroadcast(DataBroadcastSession raised, LiveSupplyEnding why)
    {
        if (why.Why is not LiveSupplyEnd.TranscoderFellBehind)
        {
            return;
        }

        logger.LogWarning("The data broadcast of service {Service} fell behind the reading and stopped being read: {Note}", service.Value, why.Note);
        raised.Stop();
    }

    private LiveSeat Take(
        Stream into,
        Action locked,
        Action<LiveSupplyEnding> ended,
        TimeSpan patience,
        long mostHeld)
    {
        LiveSeat seat = new(into, locked, ended, patience, mostHeld, clock);
        bool late;

        lock (gate)
        {
            late = closed;

            if (!late)
            {
                seats.Add(seat);
            }
        }

        if (late)
        {
            seat.LetGo();
        }

        return seat;
    }

    private async Task<LiveSupplyStart> RaiseAsync(SessionId? replacing)
    {
        LiveSupplyStart opened;
        bool failed = false;

        try
        {
            opened = await supply.OpenAsync(network, service, replacing, stopping.Token);
        }
        catch (Exception failure) when (failure is not OperationCanceledException || !stopping.IsCancellationRequested)
        {
            failed = true;
            opened = LiveSupplyStart.Refused(
                LiveRefusal.DriverUnavailable,
                "the supply failed while the reception was being opened.",
                LiveRefusalDetail.Unsaid,
                failure);
        }

        if (opened.Stream is not { } bytes)
        {
            Close();
            TellItWasRefused(opened, failed);

            return opened;
        }

        lock (gate)
        {
            stream = bytes;
            openedAt = clock.GetTimestamp();
        }

        Task held = HoldOpenAsync(bytes);
        Task holding = BackgroundWork.Start(
            logger,
            stopping.Token,
            () => held,
            "Holding the driver session {SessionId} open for the live reception of {Network}:{Service} failed",
            bytes.Supply.Value,
            network.Value,
            service.Value);

        Holding = holding;
        carrying = CarryAsync(bytes, holding);

        logger.LogInformation(
            "Live reception of {Network}:{Service} opened as driver session {SessionId}",
            network.Value,
            service.Value,
            bytes.Supply.Value);

        return opened;
    }

    private void TellItWasRefused(LiveSupplyStart refused, bool failed)
    {
        if (failed)
        {
            logger.LogError(
                refused.Cause,
                "Live reception of {Network}:{Service} failed while it was being opened",
                network.Value,
                service.Value);

            return;
        }

        LogLevel level = refused.Refusal is LiveRefusal.NoSuchChannel or LiveRefusal.NoTunerFree
            ? LogLevel.Information
            : LogLevel.Warning;

        logger.Log(
            level,
            refused.Cause,
            "Live reception of {Network}:{Service} was refused as {Refusal}: {Note}",
            network.Value,
            service.Value,
            refused.Refusal,
            refused.Note);
    }

    private async Task LivedAsync(Task<LiveSupplyStart> answered)
    {
        await answered;
        await carrying;
    }

    private async Task HoldOpenAsync(ILiveTransportStream held)
    {
        try
        {
            while (true)
            {
                await BetweenHoldsAsync();
                await held.HoldOpenUntilAsync(clock.GetUtcNow() + settings.HeldAhead, stopping.Token);
            }
        }
        catch (Exception gone) when (gone is OperationCanceledException or ObjectDisposedException)
        {
        }
    }

    private async Task BetweenHoldsAsync()
    {
        using CancellationTokenSource interval = new(settings.BetweenHolds, clock);
        using CancellationTokenSource either =
            CancellationTokenSource.CreateLinkedTokenSource(interval.Token, stopping.Token);

        try
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, either.Token);
        }
        catch (OperationCanceledException) when (!stopping.IsCancellationRequested)
        {
            return;
        }
    }

    private async Task CarryAsync(ILiveTransportStream from, Task holding)
    {
        byte[] mouthful = ArrayPool<byte>.Shared.Rent(LiveFeed.Mouthful);
        LiveSupplyEnding? ended = null;
        LiveSupplyEnding? said = null;
        Exception? broke = null;
        bool asked = false;

        try
        {
            int read;

            while ((read = await from.Bytes.ReadAsync(mouthful, stopping.Token)) > 0)
            {
                Feed(mouthful.AsSpan(0, read).ToArray());
            }

            asked = stopping.IsCancellationRequested;
            said = from.Ending;
            ended = said ?? LiveSupplyEnding.Of(
                LiveSupplyEnd.DriverLost,
                "the transport stream ended and the supply did not say why.");
        }
        catch (Exception gone) when (gone is IOException or ObjectDisposedException or OperationCanceledException)
        {
            asked = stopping.IsCancellationRequested;
            said = from.Ending;
            ended = said;
            broke = gone is OperationCanceledException ? null : gone;
        }
        finally
        {
            try
            {
                EndEverySeat(ended);
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(mouthful);
                Close();
                await Task.WhenAny(holding);
                await from.DisposeAsync();
            }
        }

        TellHowItEnded(from.Supply, said, asked, broke);
    }

    private void TellHowItEnded(SessionId session, LiveSupplyEnding? said, bool asked, Exception? broke)
    {
        double seconds = Math.Round(clock.GetElapsedTime(openedAt).TotalSeconds, 1);

        if (said is { Why: not LiveSupplyEnd.LetGo } unasked)
        {
            logger.Log(
                LevelOf(unasked.Why),
                unasked.Cause ?? broke,
                "Live reception of {Network}:{Service} ended as {SupplyEnding} after {Seconds} second(s), "
                + "driver session {SessionId}: {SupplyNote}",
                network.Value,
                service.Value,
                unasked.Why,
                seconds,
                session.Value,
                unasked.Note);

            return;
        }

        if (asked || said is not null)
        {
            logger.LogInformation(
                "Live reception of {Network}:{Service} closed after {Seconds} second(s), driver session {SessionId}",
                network.Value,
                service.Value,
                seconds,
                session.Value);

            return;
        }

        logger.LogError(
            broke,
            "Live reception of {Network}:{Service} stopped being read after {Seconds} second(s) and the supply did not say why, "
            + "driver session {SessionId}",
            network.Value,
            service.Value,
            seconds,
            session.Value);
    }

    private static LogLevel LevelOf(LiveSupplyEnd why)
        => why switch
        {
            LiveSupplyEnd.TakenForARecording or LiveSupplyEnd.DriverDraining or LiveSupplyEnd.StoppedByAnother => LogLevel.Information,
            LiveSupplyEnd.TunerFailed or LiveSupplyEnd.DriverLost => LogLevel.Error,
            _ => LogLevel.Warning,
        };

    private void Feed(ReadOnlyMemory<byte> mouthful)
    {
        lock (gate)
        {
            fed = true;
        }

        foreach (LiveSeat seat in Seated())
        {
            if (seat.Offer(mouthful))
            {
                continue;
            }

            Drop(seat);

            if (seat.FellBehind)
            {
                seat.Ended(LiveSupplyEnding.Of(
                    LiveSupplyEnd.TranscoderFellBehind,
                    $"the transcoder left more than {seat.MostHeld} bytes, or bytes older than {seat.Patience}, untaken."));
            }

            seat.NoMore();
        }
    }

    private void EndEverySeat(LiveSupplyEnding? why)
    {
        foreach (LiveSeat seat in Seated())
        {
            if (why is { } ending)
            {
                seat.Ended(ending);
            }

            seat.NoMore();
        }
    }

    private IReadOnlyList<LiveSeat> Seated()
    {
        lock (gate)
        {
            return [.. seats];
        }
    }
}

internal sealed class LiveSeat
{
    private const long NothingWaiting = long.MinValue;

    private readonly Stream into;

    private readonly Action locked;

    private readonly Action<LiveSupplyEnding> ended;

    private readonly TimeSpan patience;

    private readonly long mostHeld;

    private readonly TimeProvider clock;

    private readonly Channel<Offered> backlog = Channel.CreateUnbounded<Offered>(
        new UnboundedChannelOptions { SingleReader = true });

    private readonly CancellationTokenSource letGo = new();

    private long waitingSince = NothingWaiting;

    private long held;

    private int refused;

    private int behind;

    private int noMore;

    private int emptied;

    private int closed;

    internal LiveSeat(
        Stream into,
        Action locked,
        Action<LiveSupplyEnding> ended,
        TimeSpan patience,
        long mostHeld,
        TimeProvider clock)
    {
        this.into = into;
        this.locked = locked;
        this.ended = ended;
        this.patience = patience;
        this.mostHeld = mostHeld;
        this.clock = clock;
        Pumping = PumpAsync();
    }

    internal Task Pumping { get; }

    internal CancellationToken LetGoOf => letGo.Token;

    internal TimeSpan Patience => patience;

    internal long MostHeld => mostHeld;

    internal bool FellBehind => Volatile.Read(ref behind) is not 0;

    private bool WaitedTooLong
    {
        get
        {
            long since = Volatile.Read(ref waitingSince);

            return since is not NothingWaiting && clock.GetUtcNow().UtcTicks - since > patience.Ticks;
        }
    }

    internal bool Offer(ReadOnlyMemory<byte> mouthful)
    {
        if (letGo.IsCancellationRequested || Volatile.Read(ref refused) is not 0 || FellBehind)
        {
            return false;
        }

        if (WaitedTooLong || Volatile.Read(ref held) + mouthful.Length > mostHeld)
        {
            Interlocked.Exchange(ref behind, 1);

            return false;
        }

        Interlocked.Add(ref held, mouthful.Length);

        return backlog.Writer.TryWrite(new Offered(mouthful, clock.GetUtcNow().UtcTicks));
    }

    internal void LetGo()
    {
        letGo.Cancel();
        backlog.Writer.TryComplete();
    }

    internal void Ended(LiveSupplyEnding why) => ended(why);

    internal void NoMore()
    {
        Interlocked.Exchange(ref noMore, 1);
        backlog.Writer.TryComplete();

        if (Volatile.Read(ref emptied) is not 0)
        {
            Close();
        }
    }

    private async Task PumpAsync()
    {
        bool wroteAllThatWasOffered = false;

        try
        {
            await WriteWhatIsOfferedAsync();

            wroteAllThatWasOffered = true;
        }
        catch (Exception gone) when (gone is IOException or ObjectDisposedException or OperationCanceledException)
        {
        }
        finally
        {
            if (!wroteAllThatWasOffered)
            {
                Interlocked.Exchange(ref refused, 1);
            }

            Interlocked.Exchange(ref emptied, 1);

            if (Volatile.Read(ref noMore) is not 0)
            {
                Close();
            }
        }
    }

    private async Task WriteWhatIsOfferedAsync()
    {
        bool fed = false;
        ChannelReader<Offered> queued = backlog.Reader;

        while (await queued.WaitToReadAsync(letGo.Token))
        {
            while (queued.TryRead(out Offered next))
            {
                Volatile.Write(ref waitingSince, next.At);

                await into.WriteAsync(next.Bytes, letGo.Token);
                await into.FlushAsync(letGo.Token);

                Volatile.Write(ref waitingSince, NothingWaiting);
                Interlocked.Add(ref held, -next.Bytes.Length);

                if (!fed)
                {
                    fed = true;
                    locked();
                }
            }
        }
    }

    private void Close()
    {
        if (Interlocked.Exchange(ref closed, 1) is not 0)
        {
            return;
        }

        try
        {
            into.Close();
        }
        catch (Exception gone) when (gone is IOException or ObjectDisposedException)
        {
            return;
        }
    }

    private readonly record struct Offered(ReadOnlyMemory<byte> Bytes, long At);
}
