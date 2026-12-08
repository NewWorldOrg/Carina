using Carina.Domain.Driver;
using Carina.Domain.Streaming;
using Carina.Infrastructure.Hosting;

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
    private readonly JobRounds rounds = new(logger, clock, "A sweep for stray live sessions");

    public const string LetGoBecause = "no viewer in this app is behind this session";

    private readonly HashSet<SessionId> straysTold = [];

    private readonly Lock turn = new();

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

            if (await rounds.RunAsync(() => SweepAsync(stoppingToken), stoppingToken) is RoundEnd.Stopped)
            {
                break;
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
        SessionSnapshot[] strays = [.. held.Where(session => Stray(session, ours))];

        ForgetStraysThatAreGone(strays);

        foreach (SessionSnapshot stray in strays)
        {
            bool news = FirstSeen(stray.SessionId);

            logger.Log(
                news ? LogLevel.Warning : LogLevel.Debug,
                "The driver holds the live session {SessionId} on {DeviceId}, started at {StartedAt} and open "
                + "until {EndsAt}, that no viewer in this app is behind; letting it go so the tuner is free.",
                stray.SessionId.Value,
                stray.DeviceId,
                stray.StartedAt,
                stray.EndsAt);

            DriverCall<SessionSnapshot> stopped = await driver.StopSessionAsync(stray.SessionId, LetGoBecause, cancellationToken);

            TellIfItCouldNotBeStopped(stray.SessionId, stopped, news);
        }
    }

    private void ForgetStraysThatAreGone(IReadOnlyCollection<SessionSnapshot> strays)
    {
        lock (turn)
        {
            straysTold.IntersectWith(strays.Select(stray => stray.SessionId));
        }
    }

    private bool FirstSeen(SessionId stray)
    {
        lock (turn)
        {
            return straysTold.Add(stray);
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

    private void TellIfItCouldNotBeStopped(SessionId stray, DriverCall<SessionSnapshot> stopped, bool news)
    {
        if (stopped.Outcome is DriverCallOutcome.Reached)
        {
            return;
        }

        logger.Log(
            news ? LogLevel.Warning : LogLevel.Debug,
            stopped.Cause,
            "The stray live session {SessionId} could not be stopped ({Refusal}); the next sweep tries again, and "
            + "this is not written again while the driver still holds it.",
            stray.Value,
            stopped.Problem?.Title ?? stopped.Failure);
    }

    private static bool Stray(SessionSnapshot session, IReadOnlyCollection<SessionId> ours)
        => session.Purpose is SessionPurpose.Live
           && !session.Concluded
           && !ours.Contains(session.SessionId);
}
