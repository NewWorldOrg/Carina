using Carina.Domain.Driver;
using Carina.Domain.Streaming;

using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

using Puppis.Contracts;

namespace Carina.Infrastructure.Streaming;

public sealed class LiveStraySweep(
    IDriverClient driver,
    ILiveLeases leases,
    LiveStraySettings settings,
    TimeProvider clock,
    ILogger<LiveStraySweep> logger) : BackgroundService
{
    public const string LetGoBecause = "no viewer in this app is behind this session";

    private int unanswered;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        TimeSpan waiting = settings.BeforeFirstSweep;

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(waiting, clock, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            waiting = settings.BetweenSweeps;

            try
            {
                await SweepAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception failure)
            {
                logger.LogError(failure, "A sweep for stray live sessions failed; the next one is unaffected.");
            }
        }
    }

    public async Task SweepAsync(CancellationToken cancellationToken)
    {
        DriverCall<IReadOnlyList<SessionSnapshot>> asked = await driver.GetActiveSessionsAsync(cancellationToken);

        if (!asked.TryGetValue(out IReadOnlyList<SessionSnapshot>? held))
        {
            TellTheSessionsCouldNotBeRead(asked);

            return;
        }

        if (Interlocked.Exchange(ref unanswered, 0) is 1)
        {
            logger.LogInformation("The driver says again which sessions it holds, and they are swept for stray live sessions.");
        }

        IReadOnlyCollection<SessionId> ours = leases.Held;

        foreach (SessionSnapshot stray in held.Where(session => Stray(session, ours)))
        {
            logger.LogWarning(
                "The driver holds the live session {SessionId} on {DeviceId}, started at {StartedAt} and open "
                + "until {EndsAt}, that no viewer in this app is behind; letting it go so the tuner is free.",
                stray.SessionId.Value,
                stray.DeviceId,
                stray.StartedAt,
                stray.EndsAt);

            DriverCall<SessionSnapshot> stopped = await driver.StopSessionAsync(stray.SessionId, LetGoBecause, cancellationToken);

            TellIfItCouldNotBeStopped(stray.SessionId, stopped);
        }
    }

    private void TellTheSessionsCouldNotBeRead(DriverCall<IReadOnlyList<SessionSnapshot>> asked)
    {
        if (Interlocked.Exchange(ref unanswered, 1) is 0)
        {
            logger.LogWarning(
                asked.Cause,
                "The driver did not say which sessions it holds ({Refusal}), so nothing is swept for stray live sessions; "
                + "this is not written again until it answers.",
                asked.Problem?.Title ?? asked.Failure);
        }
    }

    private void TellIfItCouldNotBeStopped(SessionId stray, DriverCall<SessionSnapshot> stopped)
    {
        if (stopped.Outcome is DriverCallOutcome.Reached)
        {
            return;
        }

        logger.LogWarning(
            stopped.Cause,
            "The stray live session {SessionId} could not be stopped ({Refusal}); the next sweep tries again",
            stray.Value,
            stopped.Problem?.Title ?? stopped.Failure);
    }

    private static bool Stray(SessionSnapshot session, IReadOnlyCollection<SessionId> ours)
        => session.Purpose is SessionPurpose.Live
           && !session.Concluded
           && !ours.Contains(session.SessionId);
}
