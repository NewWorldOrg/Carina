using Carina.Domain.Driver;
using Carina.Domain.DriverStatus;

using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

using Puppis.Contracts;

namespace Carina.Infrastructure.Driver;

public sealed class DriverConnectionSupervisor(
    IDriverClient client,
    DriverConnectionMonitor monitor,
    DriverSignalRelay signals,
    IDriverSessionResyncHook resyncHook,
    DriverSupervisionSettings settings,
    TimeProvider timeProvider,
    ILogger<DriverConnectionSupervisor> logger) : BackgroundService
{
    private enum ServeOutcome
    {
        NeverReached,
        Lost,
        Alive,
        Draining,
        FeedEnded,
    }

    private readonly DriverReconnectCadence cadence = new(settings);

    private DriverHello? adopted;

    private bool answering;

    private bool everAnswered;

    private bool silenceTold;

    private long silentSince = timeProvider.GetTimestamp();

    private string? instanceSeen;

    private string lackingTold = string.Empty;

    private bool drainingTold;

    private bool sessionListRefusalTold;

    private bool feedRefusalTold;

    private bool briefFeedTold;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            Serve serve = Serve.Of(ServeOutcome.NeverReached);

            try
            {
                serve = await ServeOnceAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception error)
            {
                logger.LogError(error, "The driver connection loop failed; it will retry.");
            }

            if (serve.Outcome is not (ServeOutcome.Alive or ServeOutcome.Draining))
            {
                monitor.Record(DriverObservation.NotConnected);
            }

            TimeSpan pause = serve.Outcome switch
            {
                ServeOutcome.Draining => cadence.WhileDraining(),
                ServeOutcome.FeedEnded => cadence.AfterFeed(serve.Held),
                _ => cadence.AfterSetback(),
            };

            try
            {
                await Task.Delay(pause, timeProvider, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private async Task<Serve> ServeOnceAsync(CancellationToken stoppingToken)
    {
        DriverCall<DriverHello> health = await client.GetHealthAsync(stoppingToken);

        if (!health.TryGetValue(out DriverHello? hello))
        {
            Silent(health.Problem?.Title ?? health.Failure, health.Cause);

            return Serve.Of(ServeOutcome.NeverReached);
        }

        Answering(hello);

        string[] missing = settings.ExpectedCapabilities
            .Where(capability => !hello.Supports(capability))
            .ToArray();

        Lacking(missing);

        DriverObservation observation = DriverObservation.Of(hello, missing);
        monitor.Record(observation);

        if (hello.IsDifferentInstanceFrom(adopted))
        {
            DriverCall<IReadOnlyList<SessionSnapshot>> sessions = await client.GetActiveSessionsAsync(stoppingToken);

            if (sessions.Outcome is DriverCallOutcome.Unreachable)
            {
                Silent(sessions.Failure, sessions.Cause);

                return Serve.Of(ServeOutcome.Lost);
            }

            if (!sessions.TryGetValue(out IReadOnlyList<SessionSnapshot>? held))
            {
                logger.Log(
                    sessionListRefusalTold ? LogLevel.Debug : LogLevel.Warning,
                    "The driver refused its session list ({Problem}); it stays connected and readoption retries.",
                    sessions.Problem?.Title);

                sessionListRefusalTold = true;

                return Serve.Of(ServeOutcome.Alive);
            }

            sessionListRefusalTold = false;

            if (!await ReadoptAsync(hello, held, stoppingToken))
            {
                return Serve.Of(ServeOutcome.Alive);
            }

            DriverHello? previous = adopted;
            adopted = hello;

            if (previous is not null)
            {
                signals.Publish(DriverClientSignals.InstanceChanged);
            }
        }

        if (observation.Connection is DriverConnection.Draining)
        {
            Draining();

            return Serve.Of(ServeOutcome.Draining);
        }

        drainingTold = false;

        DriverCall<Stream> feed = await client.OpenEventsAsync(stoppingToken);

        if (feed.Outcome is DriverCallOutcome.Refused)
        {
            logger.Log(
                feedRefusalTold ? LogLevel.Debug : LogLevel.Warning,
                "The driver refused its event feed ({Problem}); it stays connected without the feed, which is "
                + "asked for again.",
                feed.Problem?.Title);

            feedRefusalTold = true;

            return Serve.Of(ServeOutcome.Alive);
        }

        if (!feed.TryGetValue(out Stream? stream))
        {
            Silent(feed.Failure, feed.Cause);

            return Serve.Of(ServeOutcome.Lost);
        }

        feedRefusalTold = false;

        long opened = timeProvider.GetTimestamp();
        Exception? broke = null;

        try
        {
            await using Stream events = stream;

            await foreach (string name in SseFrames.ReadNamesAsync(events, stoppingToken))
            {
                if (!DriverEvents.IsKnown(name))
                {
                    continue;
                }

                if (name == DriverEvents.Draining
                    && observation.Connection is not DriverConnection.Draining)
                {
                    observation = observation.WhileDraining();
                    monitor.Record(observation);

                    Draining();
                }

                signals.Publish(name);
            }
        }
        catch (Exception error) when (error is IOException or HttpRequestException)
        {
            broke = error;
        }

        TimeSpan dwelt = timeProvider.GetElapsedTime(opened);

        FeedEnded(dwelt, broke);

        return new Serve(ServeOutcome.FeedEnded, dwelt);
    }

    private void Silent(string? reason, Exception? cause)
    {
        if (answering)
        {
            silentSince = timeProvider.GetTimestamp();
        }

        answering = false;

        if (silenceTold)
        {
            logger.LogDebug(cause, "The driver still does not answer ({Reason}).", reason);

            return;
        }

        silenceTold = true;

        if (everAnswered)
        {
            logger.LogWarning(
                cause,
                "The driver stopped answering ({Reason}); what needs it fails until it answers again, and it is "
                + "asked again until it does.",
                reason);

            return;
        }

        logger.LogWarning(
            cause,
            "The driver has not answered since this app started ({Reason}); what needs it fails until it does, "
            + "and it is asked again until it does.",
            reason);
    }

    private void Answering(DriverHello hello)
    {
        if (!answering && everAnswered)
        {
            logger.LogInformation(
                "The driver answers again after {Seconds:0} second(s) of silence: instance {Instance}, version "
                + "{Version}, protocol {Protocol}.",
                timeProvider.GetElapsedTime(silentSince).TotalSeconds,
                hello.InstanceId,
                hello.Version,
                hello.ProtocolVersion);
        }

        if (!everAnswered)
        {
            logger.LogInformation(
                "The driver answers: instance {Instance}, version {Version}, protocol {Protocol}.",
                hello.InstanceId,
                hello.Version,
                hello.ProtocolVersion);
        }

        if (instanceSeen is { } previous && !string.Equals(previous, hello.InstanceId, StringComparison.Ordinal))
        {
            lackingTold = string.Empty;

            logger.LogInformation(
                "The driver was started anew: instance {Instance} answers where {Previous} did, and the sessions "
                + "it holds are taken up again.",
                hello.InstanceId,
                previous);
        }

        instanceSeen = hello.InstanceId;
        answering = true;
        everAnswered = true;
        silenceTold = false;
    }

    private void Lacking(string[] missing)
    {
        string named = string.Join(", ", missing);

        if (string.Equals(named, lackingTold, StringComparison.Ordinal))
        {
            return;
        }

        lackingTold = named;

        if (missing.Length is 0)
        {
            logger.LogInformation("The driver now answers with every capability this app expects of it.");

            return;
        }

        logger.LogWarning(
            "The driver answers without capabilities this app expects of it ({Missing}); it stays connected and "
            + "is shown as lacking them.",
            named);
    }

    private void Draining()
    {
        if (drainingTold)
        {
            return;
        }

        drainingTold = true;

        logger.LogInformation("The driver says it is draining; it is asked again until it answers as ready.");
    }

    private void FeedEnded(TimeSpan held, Exception? broke)
    {
        bool brief = held < settings.MinimumFeedDwell;
        LogLevel level = broke is null ? LogLevel.Information : LogLevel.Warning;

        logger.Log(
            brief && briefFeedTold ? LogLevel.Debug : level,
            broke,
            "The driver's event feed ended after {Seconds:0.0} second(s); the driver is asked whether it still "
            + "answers and the feed is opened again.",
            held.TotalSeconds);

        briefFeedTold = brief;
    }

    private async Task<bool> ReadoptAsync(
        DriverHello hello,
        IReadOnlyList<SessionSnapshot> held,
        CancellationToken stoppingToken)
    {
        try
        {
            await resyncHook.ReadoptAsync(hello, held, stoppingToken);

            return true;
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception error)
        {
            logger.LogError(
                error,
                "Readopting the sessions held by the driver failed; it stays connected and readoption retries.");

            return false;
        }
    }

    private readonly record struct Serve(ServeOutcome Outcome, TimeSpan Held)
    {
        public static Serve Of(ServeOutcome outcome) => new(outcome, TimeSpan.Zero);
    }
}
