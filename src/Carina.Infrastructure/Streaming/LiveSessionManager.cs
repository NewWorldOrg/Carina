using Carina.Domain.Channels;
using Carina.Domain.Events;
using Carina.Domain.Streaming;

using Microsoft.Extensions.Logging;

using Puppis.Contracts;

namespace Carina.Infrastructure.Streaming;

public sealed class LiveSessionManager(
    LiveSessionSettings settings,
    LiveFanoutSettings fanouts,
    LiveTranscodeSettings transcoding,
    ILiveSupply supply,
    ILiveTranscoderFactory transcoders,
    TimeProvider clock,
    IAppEventPublisher events,
    ILogger<LiveSessionManager> logger) : ILiveSessionManager, ILiveSessionLedger, IAsyncDisposable
{
    public const int Attempts = 2;

    private readonly Lock gate = new();

    private readonly Dictionary<LiveSessionKey, LiveSession> sessions = [];

    private readonly Dictionary<(NetworkId Network, ServiceId Service), LiveReception> receptions = [];

    private readonly List<LiveSession> leaving = [];

    public IReadOnlyList<LiveSessionKey> Keys
    {
        get
        {
            lock (gate)
            {
                return [.. sessions.Keys];
            }
        }
    }

    public async Task<IReadOnlyList<LiveSessionView>> RunningAsync(CancellationToken cancellationToken)
    {
        IReadOnlyDictionary<SessionId, long> onTheWayIn = await supply.DroppedOnTheWayInAsync(cancellationToken);
        List<LiveSession> running;

        lock (gate)
        {
            running = [.. sessions.Values];
        }

        return
        [
            .. running.Select(session => new LiveSessionView(
                session.Key,
                session.Viewers,
                session.Startup.Current ?? LiveStartup.NotStarted,
                session.Dropped,
                session.Queued,
                session.Watching,
                Lost(session, onTheWayIn))),
        ];
    }

    private static long? Lost(LiveSession session, IReadOnlyDictionary<SessionId, long> onTheWayIn)
        => session.Supply is { } supplied && onTheWayIn.TryGetValue(supplied, out long dropped)
            ? dropped
            : null;

    public int Viewers(LiveSessionKey key)
    {
        ArgumentNullException.ThrowIfNull(key);

        lock (gate)
        {
            return sessions.TryGetValue(key, out LiveSession? session) ? session.Viewers : 0;
        }
    }

    public ILiveStartup? Startup(LiveSessionKey key)
    {
        ArgumentNullException.ThrowIfNull(key);

        lock (gate)
        {
            return sessions.TryGetValue(key, out LiveSession? session) ? session.Startup : null;
        }
    }

    public async Task<LiveJoin> JoinAsync(LiveSessionKey key, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(key);

        LiveJoin join = await SeatedAsync(key, cancellationToken);

        return join.Refusal is LiveRefusal.NoTunerFree
            ? await SeatedAfterLettingGoAsync(key, join, cancellationToken)
            : join;
    }

    public async Task<SessionId?> StopIfNobodyIsWatchingAsync(LiveSessionKey key, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(key);

        LiveSession? running;
        List<LiveSession> letting;

        lock (gate)
        {
            running = sessions.GetValueOrDefault(key);
            letting = [.. StillLettingGo().Where(session => session.Key.Equals(key))];
        }

        if (running is not null && running.CloseIfNobodyIsWatching())
        {
            letting.Add(running);
        }

        if (letting.Count is 0)
        {
            return null;
        }

        return await ReleasedAsync(letting).WaitAsync(cancellationToken)
            ? LetGoOnTheDriver(letting)
            : null;
    }

    private static SessionId? LetGoOnTheDriver(IReadOnlyList<LiveSession> letting)
    {
        SessionId[] supplies =
        [
            .. letting
                .Select(session => session.Reception)
                .Distinct()
                .Where(reading => reading.IsClosed)
                .Select(reading => reading.Supply)
                .OfType<SessionId>()
                .Distinct(),
        ];

        return supplies.Length is 1 ? supplies[0] : null;
    }

    public async Task<LiveHandover> HandOverAsync(LiveChannelKey channel, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(channel);

        LiveReception reading;

        lock (gate)
        {
            reading = Receiving(channel.Network, channel.Service);
        }

        LiveSupplyStart opened;

        try
        {
            opened = await reading.OpenAsync(cancellationToken);
        }
        catch (Exception)
        {
            reading.Detach();

            throw;
        }

        if (opened.Stream is null)
        {
            reading.Detach();

            return LiveHandover.Refused(opened.Refusal!.Value);
        }

        return LiveHandover.Carrying(new LiveHandedOverReading(reading, settings, clock, logger));
    }

    public IDisposable Reach(LiveChannelKey channel, SessionId? replacing)
    {
        ArgumentNullException.ThrowIfNull(channel);

        LiveReception reading;

        lock (gate)
        {
            reading = Receiving(channel.Network, channel.Service);
        }

        reading.Open(replacing);

        return new Reached(reading);
    }

    public async ValueTask DisposeAsync()
    {
        List<LiveSession> closing;
        List<LiveReception> reading;

        lock (gate)
        {
            closing = [.. sessions.Values];
            reading = [.. receptions.Values];
        }

        foreach (LiveSession session in closing)
        {
            session.Close();
        }

        await Task.WhenAll(closing.Select(session => session.Life));

        foreach (LiveReception reception in reading)
        {
            reception.Close();
        }

        await Task.WhenAll(reading.Select(reception => reception.Life));
        await Task.WhenAll(reading.Select(reception => reception.Holding));
    }

    private async Task<LiveJoin> SeatedAsync(LiveSessionKey key, CancellationToken cancellationToken)
    {
        for (int attempt = 0; attempt < Attempts; attempt++)
        {
            if (await Expected(key).JoinAsync(cancellationToken) is { } join)
            {
                return join;
            }
        }

        LiveJoin refused = LiveJoin.Refused(
            LiveRefusal.TranscoderWouldNotStart,
            "what the transcoder wrote ended before a viewer could be seated.");

        logger.LogWarning(
            "A live session on {Key} was refused as {Refusal}: {Note}",
            key.ToString(),
            refused.Refusal,
            refused.Note);

        return refused;
    }

    private async Task<LiveJoin> SeatedAfterLettingGoAsync(
        LiveSessionKey key,
        LiveJoin refused,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<LiveSession> letting = LetGoOfWhatNobodyIsWatching(key);

        if (letting.Count is 0)
        {
            return refused;
        }

        using CancellationTokenSource deadline = new(settings.LongestWaitForATunerToComeFree, clock);
        using CancellationTokenSource leash =
            CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, deadline.Token);

        if (!await WithinAsync(ReleasedAsync(letting), leash.Token, cancellationToken))
        {
            return refused;
        }

        LiveJoin again = await SeatedAsync(key, cancellationToken);

        if (again.Refusal is not LiveRefusal.TooManyAlready || letting.All(session => session.Life.IsCompleted))
        {
            return again;
        }

        return await WithinAsync(EndedAsync(letting), leash.Token, cancellationToken)
            ? await SeatedAsync(key, cancellationToken)
            : again;
    }

    private List<LiveSession> LetGoOfWhatNobodyIsWatching(LiveSessionKey asked)
    {
        List<LiveSession> candidates;
        List<LiveSession> going;

        lock (gate)
        {
            candidates =
            [
                .. sessions.Values.Where(session => !session.Key.Equals(asked) && session.NobodyIsWatching),
            ];
            going = [.. StillLettingGo().Where(session => !session.Key.Equals(asked))];
        }

        List<LiveSession> given = [];

        foreach (LiveSession session in candidates)
        {
            if (session.CloseIfNobodyIsWatching())
            {
                given.Add(session);
            }
        }

        return [.. given, .. going];
    }

    private static async Task<bool> WithinAsync(
        Task<bool> waiting,
        CancellationToken leash,
        CancellationToken cancellationToken)
    {
        try
        {
            return await waiting.WaitAsync(leash);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return false;
        }
    }

    private static async Task<bool> ReleasedAsync(IReadOnlyList<LiveSession> letting)
    {
        await Task.WhenAll(letting.Select(session => session.Released));

        LiveReception[] closing =
        [
            .. letting.Select(session => session.Reception).Distinct().Where(reading => reading.IsClosed),
        ];

        await Task.WhenAll(closing.Select(reading => reading.Life));

        return closing.Length > 0;
    }

    private static async Task<bool> EndedAsync(IReadOnlyList<LiveSession> letting)
    {
        await Task.WhenAll(letting.Select(session => session.Life));

        return true;
    }

    private IReadOnlyList<LiveSession> StillLettingGo()
    {
        leaving.RemoveAll(HasLetGo);

        return [.. leaving];
    }

    private static bool HasLetGo(LiveSession gone)
        => gone.Released.IsCompleted && (!gone.Reception.IsClosed || gone.Reception.Life.IsCompleted);

    private LiveSession Expected(LiveSessionKey key)
    {
        LiveSession raised;

        lock (gate)
        {
            if (sessions.TryGetValue(key, out LiveSession? running) && running.Expect())
            {
                return running;
            }

            raised = new LiveSession(
                key,
                fanouts,
                settings,
                transcoding,
                Receiving(key.Network, key.Service),
                transcoders,
                clock,
                logger,
                Forget);

            sessions[key] = raised;
            raised.Expect();
            raised.Start();
        }

        events.Signal(AppEventName.Live);

        return raised;
    }

    private LiveReception Receiving(NetworkId network, ServiceId service)
    {
        (NetworkId Network, ServiceId Service) channel = (network, service);

        if (receptions.TryGetValue(channel, out LiveReception? reading) && reading.Attach())
        {
            return reading;
        }

        LiveReception raised = new(network, service, supply, settings, clock, logger, Forget);

        receptions[channel] = raised;
        raised.Attach();

        return raised;
    }

    private void Forget(LiveReception reception)
    {
        lock (gate)
        {
            (NetworkId Network, ServiceId Service) channel = (reception.Network, reception.Service);

            if (receptions.TryGetValue(channel, out LiveReception? held) && ReferenceEquals(held, reception))
            {
                receptions.Remove(channel);
            }
        }
    }

    private void Forget(LiveSession session)
    {
        bool forgotten;

        lock (gate)
        {
            forgotten = sessions.TryGetValue(session.Key, out LiveSession? held)
                        && ReferenceEquals(held, session)
                        && sessions.Remove(session.Key);

            leaving.RemoveAll(HasLetGo);

            if (forgotten)
            {
                leaving.Add(session);
            }
        }

        if (forgotten)
        {
            events.Signal(AppEventName.Live);
        }
    }

    private sealed class Reached(LiveReception reading) : IDisposable
    {
        private int letGo;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref letGo, 1) is 0)
            {
                reading.Detach();
            }
        }
    }
}
