using System.Collections.ObjectModel;

using Carina.Domain.Channels;
using Carina.Domain.Driver;
using Carina.Domain.DriverStatus;
using Carina.Domain.Streaming;
using Carina.Infrastructure.Collection;
using Carina.Infrastructure.Logs;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using Puppis.Contracts;

namespace Carina.Infrastructure.Streaming;

public sealed class DriverLiveSupply(
    IDriverClient driver,
    IDriverStatusReader status,
    ILiveLeases leases,
    IServiceScopeFactory scopes,
    ILogger<DriverLiveSupply> logger) : ILiveSupply
{
    public const string NoStreamBecause = "no viewer stream could be opened on the session";

    public const string GivenUpBecause = "the viewer gave up before the stream was open";

    public const string NeverAnsweredBecause = "the driver never said whether this session was started";

    private int lossesUnread;

    public async Task<LiveSupplyStart> OpenAsync(
        NetworkId network,
        ServiceId service,
        SessionId? replacing,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(network);
        ArgumentNullException.ThrowIfNull(service);

        TuningResolution resolution = await ResolveAsync(network, service, cancellationToken);

        if (resolution.Tuning is not { } tuning)
        {
            return LiveSupplyStart.Refused(
                Refusal(resolution.Refusal),
                $"the service {network.Value}:{service.Value} cannot be tuned ({resolution.Refusal}).");
        }

        TuneParams tune = tuning.Typed();
        DriverCall<DriverHello>? health = replacing is null ? null : await driver.GetHealthAsync(cancellationToken);
        SessionId? replaced = health is not null && Replaces(health) ? replacing : null;
        SessionId sessionId = LiveSessions.Fresh();

        leases.Take(sessionId);

        DriverCall<SessionSnapshot> started;

        try
        {
            started = await driver.StartSessionAsync(
                new StartSessionRequest
                {
                    SessionId = sessionId,
                    Purpose = SessionPurpose.Live,
                    Tuning = tune.ToLegacyRequest(),
                    Tune = tune,
                    ReplacesSessionId = replaced,
                },
                cancellationToken);
        }
        catch (Exception)
        {
            SayIfTheReplacementWasNotAsked(health, replacing, sessionId, null);
            await LetGoAsync(sessionId, NeverAnsweredBecause);

            throw;
        }

        SayIfTheReplacementWasNotAsked(health, replacing, sessionId, started);

        if (!started.TryGetValue(out SessionSnapshot? session))
        {
            if (started.Outcome is DriverCallOutcome.Unreachable)
            {
                await LetGoAsync(sessionId, NeverAnsweredBecause, LogLevel.Debug);
            }
            else
            {
                leases.LetGo(sessionId);
            }

            return await RefusedAsync(started, tune, (network, service), cancellationToken);
        }

        if (session.State is SessionState.Failed)
        {
            leases.LetGo(sessionId);

            return LiveSupplyStart.Refused(
                LiveRefusal.WouldNotTune,
                session.FailureCause ?? session.FirstFault ?? "the driver could not tune this channel.",
                SessionRefusalReading.TuneFailureIn(session) is { } named
                    ? LiveRefusalDetail.Of(named)
                    : LiveRefusalDetail.Unsaid);
        }

        DriverCall<Stream> opened;

        try
        {
            opened = await driver.OpenSessionStreamAsync(sessionId, DriverEndpoints.ViewerSubscriber, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            await LetGoAsync(sessionId, GivenUpBecause);

            throw;
        }

        if (!opened.TryGetValue(out Stream? bytes))
        {
            await LetGoAsync(
                sessionId,
                NoStreamBecause,
                opened.Outcome is DriverCallOutcome.Unreachable ? LogLevel.Debug : LogLevel.Warning);

            return await RefusedAsync(opened, tune, (network, service), cancellationToken);
        }

        return LiveSupplyStart.Opened(
            new DriverTransportStream(
                sessionId,
                bytes,
                driver,
                status,
                leases,
                logger,
                session.EndsAt ?? session.StartedAt));
    }

    public async Task<IReadOnlyDictionary<SessionId, long>> DroppedOnTheWayInAsync(CancellationToken cancellationToken)
    {
        DriverCall<IReadOnlyList<SessionSnapshot>> asked = await driver.GetActiveSessionsAsync(cancellationToken);

        if (!asked.TryGetValue(out IReadOnlyList<SessionSnapshot>? held))
        {
            TellTheLossesCouldNotBeRead(asked);

            return ReadOnlyDictionary<SessionId, long>.Empty;
        }

        if (Interlocked.Exchange(ref lossesUnread, 0) is 1)
        {
            logger.LogInformation("The driver says again what its live sessions lost on the way in");
        }

        Dictionary<SessionId, long> counted = [];

        foreach (SessionSnapshot session in held)
        {
            counted[session.SessionId] = session.ViewerLosses.Sum(loss => loss.ChunksDroppedSinceItJoined);
        }

        return counted;
    }

    public static LiveRefusal Refusal(TuningRefusal refusal)
        => refusal switch
        {
            TuningRefusal.NoSuchService or TuningRefusal.NoSelectedChannel => LiveRefusal.NoSuchChannel,
            TuningRefusal.NoTunerForSystem => LiveRefusal.NoTunerFree,
            _ => LiveRefusal.DriverUnavailable,
        };

    public static LiveRefusal Refusal(DriverProblem problem)
    {
        ArgumentNullException.ThrowIfNull(problem);

        return problem.Title switch
        {
            SessionRefusalTitles.NoDeviceFree or SessionRefusalTitles.DeviceBusy => LiveRefusal.NoTunerFree,
            SessionRefusalTitles.NoLock
                or SessionRefusalTitles.NoData
                or SessionRefusalTitles.DeviceUnavailable
                or SessionRefusalTitles.FaultedDevice
                or SessionRefusalTitles.DisabledDevice
                or SessionRefusalTitles.NoDeviceOfThatKind
                or SessionRefusalTitles.WrongDeviceKind
                or SessionRefusalTitles.UnknownDevice => LiveRefusal.WouldNotTune,
            _ => LiveRefusal.DriverUnavailable,
        };
    }

    public static LiveRefusalDetail TuneFailure(DriverProblem problem)
    {
        ArgumentNullException.ThrowIfNull(problem);

        return SessionRefusalReading.TuneFailureIn(problem) is { } named
            ? LiveRefusalDetail.Of(named)
            : LiveRefusalDetail.Unsaid;
    }

    public static LiveRefusalDetail Holding(IEnumerable<TunerSnapshot> tuners, TunerKind kind)
    {
        ArgumentNullException.ThrowIfNull(tuners);

        SessionPurpose[] purposes =
        [
            .. tuners
                .Where(tuner => tuner.Kind == kind)
                .Select(tuner => tuner.CurrentSession?.Purpose ?? SessionPurpose.Unspecified),
        ];

        if (purposes.Contains(SessionPurpose.Recording))
        {
            return LiveRefusalDetail.Of(LiveTunerHolder.ARecording);
        }

        return purposes.Contains(SessionPurpose.Live)
            ? LiveRefusalDetail.Of(LiveTunerHolder.AnotherViewer)
            : LiveRefusalDetail.Unsaid;
    }

    private void TellTheLossesCouldNotBeRead(DriverCall<IReadOnlyList<SessionSnapshot>> asked)
    {
        if (Interlocked.Exchange(ref lossesUnread, 1) is 0)
        {
            logger.LogWarning(
                asked.Cause,
                "The driver did not say what its live sessions lost on the way in ({Refusal}); "
                + "the losses are left out until it does",
                asked.Problem?.Title ?? asked.Failure);
        }
    }

    private static bool Replaces(DriverCall<DriverHello> health)
        => health.TryGetValue(out DriverHello? hello) && hello.Supports(DriverCapabilities.SessionReplacement);

    private void SayIfTheReplacementWasNotAsked(
        DriverCall<DriverHello>? health,
        SessionId? replacing,
        SessionId fresh,
        DriverCall<SessionSnapshot>? started)
    {
        if (replacing is not { } left || health is null or { Outcome: DriverCallOutcome.Reached })
        {
            return;
        }

        if (started is null || !started.TryGetValue(out SessionSnapshot? session) || session.State is SessionState.Failed)
        {
            logger.LogDebug(
                health.Cause,
                "The driver could not be asked whether it replaces the live session {SessionId} ({Failure}); "
                + "the start that followed without replacing it did not go through either, and what stopped it is said where it is answered",
                left.Value,
                health.Failure);

            return;
        }

        logger.LogWarning(
            health.Cause,
            "The driver could not be asked whether it replaces the live session {SessionId} ({Failure}), and the live session "
            + "{Started} was started without replacing it: the driver was not told which session this one follows. "
            + "The viewer is served by the session started, and the replacement is not asked for again.",
            left.Value,
            health.Failure,
            fresh.Value);
    }

    private async Task LetGoAsync(SessionId session, string because, LogLevel whenItCannotBeReached = LogLevel.Warning)
    {
        DriverCall<SessionSnapshot> stopped;

        try
        {
            stopped = await driver.StopSessionAsync(session, because, CancellationToken.None);
        }
        finally
        {
            leases.LetGo(session);
        }

        if (stopped.Outcome is DriverCallOutcome.Unreachable)
        {
            logger.Log(
                whenItCannotBeReached,
                stopped.Cause,
                "The driver could not be reached to stop the live session {SessionId} ({Failure}); "
                + "the sweep for stray sessions lets it go",
                session.Value,
                stopped.Failure);
        }
    }

    private async Task<LiveSupplyStart> RefusedAsync<T>(
        DriverCall<T> call,
        TuneParams tune,
        (NetworkId Network, ServiceId Service) wanted,
        CancellationToken cancellationToken)
    {
        if (call.Problem is not { } problem)
        {
            return LiveSupplyStart.Refused(
                LiveRefusal.DriverUnavailable,
                call.Failure ?? "the driver could not be reached.",
                LiveRefusalDetail.Unsaid,
                call.Cause);
        }

        LiveRefusal refusal = Refusal(problem);
        string note = string.Join(" ", problem.Problems.Prepend(problem.Title));

        return refusal switch
        {
            LiveRefusal.WouldNotTune => LiveSupplyStart.Refused(refusal, note, TuneFailure(problem)),
            LiveRefusal.NoTunerFree => LiveSupplyStart.Refused(
                refusal,
                note,
                await HoldingAsync(tune.Kind, wanted, cancellationToken)),
            _ => LiveSupplyStart.Refused(refusal, note),
        };
    }

    private async Task<LiveRefusalDetail> HoldingAsync(
        TunerKind kind,
        (NetworkId Network, ServiceId Service) wanted,
        CancellationToken cancellationToken)
    {
        DriverCall<IReadOnlyList<TunerSnapshot>> tuners = await driver.GetTunersAsync(cancellationToken);

        if (tuners.Outcome is DriverCallOutcome.Unreachable)
        {
            logger.LogWarning(
                tuners.Cause,
                "The driver could not be asked what holds its {Kind} tuners ({Failure}); the refusal to show service "
                + "{NetworkId}:{ServiceId} live does not say what holds them.",
                kind,
                Clause.WithoutFullStop(tuners.Failure ?? "it gave no reason"),
                wanted.Network.Value,
                wanted.Service.Value);
        }

        return tuners.TryGetValue(out IReadOnlyList<TunerSnapshot>? seen)
            ? Holding(seen, kind)
            : LiveRefusalDetail.Unsaid;
    }

    private async Task<TuningResolution> ResolveAsync(NetworkId network, ServiceId service, CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = scopes.CreateAsyncScope();

        return await scope.ServiceProvider
            .GetRequiredService<IServiceTuningDirectory>()
            .ResolveTuningAsync(network, service, cancellationToken);
    }
}
