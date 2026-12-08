using System.Buffers;
using System.Collections.Concurrent;

using Carina.Domain.Driver;
using Carina.Domain.Programmes;
using Carina.Infrastructure.Hosting;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

using Puppis.Contracts;

namespace Carina.Infrastructure.Collection;

public sealed class RideAlongHarvester(
    IServiceScopeFactory scopes,
    IDriverClient driver,
    CollectionSettings settings,
    TimeProvider clock,
    ILogger<RideAlongHarvester> logger) : BackgroundService
{
    private readonly JobRounds rounds = new(logger, clock, "A look for sessions to ride along with");

    private readonly ConcurrentDictionary<SessionId, Task> riding = [];

    private readonly ConcurrentDictionary<SessionId, byte> ridden = [];

    private int unanswered;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!settings.RidesAlong)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            if (await rounds.RunAsync(() => JoinWhatIsOpenAsync(stoppingToken), stoppingToken) is RoundEnd.Stopped)
            {
                break;
            }

            try
            {
                await Task.Delay(settings.BetweenSessionChecks, clock, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }

        await Task.WhenAll(riding.Values.ToArray());
    }

    private async Task JoinWhatIsOpenAsync(CancellationToken stoppingToken)
    {
        DriverCall<IReadOnlyList<SessionSnapshot>> open = await driver.GetActiveSessionsAsync(stoppingToken);

        if (!open.TryGetValue(out IReadOnlyList<SessionSnapshot>? sessions))
        {
            TellTheSessionsWereNotSaid(open);

            return;
        }

        if (Interlocked.Exchange(ref unanswered, 0) is 1)
        {
            logger.LogInformation(
                "The driver says again which sessions it holds, and the guide is taken along with the ones that carry it.");
        }

        ForgetSessionsThatHaveEnded(sessions);

        foreach (SessionSnapshot session in sessions.Where(CarriesAGuideWeDoNotAlreadyAskFor))
        {
            SessionId sessionId = session.SessionId;

            if (!ridden.TryAdd(sessionId, 0))
            {
                continue;
            }

            Task rider = BackgroundWork.Start(
                logger,
                stoppingToken,
                () => RideAsync(sessionId, stoppingToken),
                "Riding along with {SessionId} failed and stops; the guide is not updated from this session any more.",
                sessionId.Value);

            riding[sessionId] = rider;
            _ = rider.ContinueWith(
                _ => riding.TryRemove(sessionId, out Task? _),
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
        }
    }

    private void TellTheSessionsWereNotSaid(DriverCall<IReadOnlyList<SessionSnapshot>> asked)
    {
        if (Interlocked.Exchange(ref unanswered, 1) is 1)
        {
            return;
        }

        logger.LogWarning(
            asked.Cause,
            "The driver did not say which sessions it holds ({Outcome}: {Reason}), so the guide is taken along with "
            + "no session; this is not written again until it answers.",
            asked.Outcome,
            asked.Problem?.Title ?? asked.Failure ?? "it answered without saying why");
    }

    private void ForgetSessionsThatHaveEnded(IReadOnlyList<SessionSnapshot> open)
    {
        HashSet<SessionId> live = open.Select(session => session.SessionId).ToHashSet();

        foreach (SessionId sessionId in ridden.Keys.Where(known => !live.Contains(known)))
        {
            ridden.TryRemove(sessionId, out byte _);
        }
    }

    private static bool CarriesAGuideWeDoNotAlreadyAskFor(SessionSnapshot session)
        => session.State is SessionState.Active
            && session.Purpose is SessionPurpose.Recording or SessionPurpose.Live;

    private async Task RideAsync(SessionId sessionId, CancellationToken stoppingToken)
    {
        DriverCall<Stream> opened = await driver.OpenSessionStreamAsync(
            sessionId,
            DriverEndpoints.PiggybackSubscriber,
            stoppingToken);

        if (!opened.TryGetValue(out Stream? stream))
        {
            logger.Log(
                opened.Outcome is DriverCallOutcome.Unreachable ? LogLevel.Warning : LogLevel.Debug,
                opened.Cause,
                "Riding along with {SessionId} could not begin ({Outcome}: {Problem}); the guide is not updated from this session.",
                sessionId.Value,
                opened.Outcome,
                opened.Problem?.Title ?? opened.Failure);

            return;
        }

        var harvest = new StreamHarvest(clock);
        var load = new RideAlongLoad(clock);
        byte[] buffer = ArrayPool<byte>.Shared.Rent(64 * 188);
        long lastSaved = clock.GetTimestamp();

        try
        {
            await using Stream riding = stream;

            while (true)
            {
                int got = await riding.ReadAsync(buffer, stoppingToken);

                if (got == 0)
                {
                    break;
                }

                RideAlongMark reading = load.Mark();

                harvest.Push(buffer.AsSpan(0, got));
                load.Read(reading, got);

                if (clock.GetElapsedTime(lastSaved) < settings.BetweenRideAlongSaves)
                {
                    continue;
                }

                await SaveAsync(harvest, load, sessionId, stoppingToken);
                lastSaved = clock.GetTimestamp();
            }
        }
        catch (Exception ending) when (ending is OperationCanceledException or IOException)
        {
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }

        await SaveAsync(harvest, load, sessionId, CancellationToken.None);
    }

    private async Task SaveAsync(
        StreamHarvest harvest,
        RideAlongLoad load,
        SessionId sessionId,
        CancellationToken cancellationToken)
    {
        RideAlongMark writing = load.Mark();

        await WriteAsync(harvest, sessionId, cancellationToken);

        load.Wrote(writing);

        logger.LogDebug(
            "Riding along with {SessionId} for {ElapsedSeconds} s read {Bytes} byte(s): reading them took "
            + "{ReadingMilliseconds} ms and allocated {AllocatedBytes} byte(s), and writing the guide down took "
            + "{WritingMilliseconds} ms.",
            sessionId.Value,
            load.Elapsed.TotalSeconds,
            load.Bytes,
            load.Reading.TotalMilliseconds,
            load.Allocated,
            load.Writing.TotalMilliseconds);
    }

    private async Task WriteAsync(StreamHarvest harvest, SessionId sessionId, CancellationToken cancellationToken)
    {
        Gathered gathered = harvest.TakeWhatIsGathered();

        if (gathered.Tables.Count == 0)
        {
            return;
        }

        try
        {
            await using AsyncServiceScope scope = scopes.CreateAsyncScope();
            ProgrammesWritten written = await scope.ServiceProvider
                .GetRequiredService<ProgrammeWriter>()
                .WriteAsync(gathered.Tables, gathered.HeardWhole, cancellationToken);

            logger.Log(
                written.Added + written.Updated + written.Discarded + written.Clamped > 0 ? LogLevel.Information : LogLevel.Debug,
                "Riding along with {SessionId} added {Added} and updated {Updated} programme(s), threw away "
                + "{Discarded} event(s) that could not be taken and cut {Clamped} programme(s) to the length kept.",
                sessionId.Value,
                written.Added,
                written.Updated,
                written.Discarded,
                written.Clamped);
        }
        catch (Exception failure) when (failure is not OperationCanceledException)
        {
            logger.LogWarning(
                failure,
                "What riding along with {SessionId} gathered could not be written down.",
                sessionId.Value);
        }
    }
}
