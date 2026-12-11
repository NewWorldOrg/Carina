using Carina.Domain.Channels;
using Carina.Infrastructure.Collection;
using Carina.Infrastructure.Logs;

using Microsoft.Extensions.Logging;

namespace Carina.Infrastructure.Logos;

public sealed record LogoRoundResult(int Visited, int LeftForTheNextSweep);

public sealed class LogoRound(
    ILogoVisitRepository visits,
    LogoVisitor visitor,
    LogoWriter writer,
    LogoSweepSettings settings,
    TimeProvider clock,
    TroublesAlreadyTold told,
    ILogger<LogoRound> logger)
{
    public const string VisitTrouble = "logo-visit";

    public const string WalkTrouble = "logo-walk";

    public const string WalkStops =
        "The driver could not be reached to start a logo visit of {NetworkId}-{TransportStreamId} ({Reason}); "
        + "this logo sweep stops here, the transports after it wait for the next sweep, and this is not written "
        + "again until the driver starts a visit.";

    public const string WalksGoOn = "The driver starts logo visits again.";

    public async Task<LogoRoundResult> WalkAsync(
        IReadOnlyList<BroadcastStream> due,
        CancellationToken interruption,
        CancellationToken abort)
    {
        ArgumentNullException.ThrowIfNull(due);

        using CancellationTokenSource walking = CancellationTokenSource.CreateLinkedTokenSource(
            interruption,
            abort);
        DateTimeOffset began = clock.GetUtcNow();
        int visited = 0;

        foreach (BroadcastStream transport in due)
        {
            if (walking.IsCancellationRequested)
            {
                break;
            }

            if (!LogoRotation.ThereIsRoomForAnotherVisit(settings, clock.GetUtcNow() - began, visited))
            {
                logger.LogInformation(
                    "A logo sweep spent its {Budget} on {Visited} transport(s); {Left} more wait for the next sweep.",
                    settings.RoundBudget,
                    visited,
                    due.Count - visited);

                break;
            }

            LogoVisitResult visit = await VisitAsync(transport, walking.Token, abort);

            TellIfTheDriverStartsVisitsAgain(visit);

            if (visit.WorthWaitingOut)
            {
                logger.LogInformation("Every tuner stayed busy; the logo sweep waits for the next round.");

                break;
            }

            await KeepAsync(transport, visit, abort);

            visited++;

            if (visit.Ending is VisitEnding.DriverUnreachable)
            {
                break;
            }
        }

        return new LogoRoundResult(visited, due.Count - visited);
    }

    private async Task<LogoVisitResult> VisitAsync(
        BroadcastStream transport,
        CancellationToken walking,
        CancellationToken abort)
    {
        try
        {
            return await visitor.VisitAsync(transport, walking);
        }
        catch (OperationCanceledException) when (!abort.IsCancellationRequested)
        {
            return LogoVisitResult.NothingCameOfIt(
                LogoVisitOutcome.Interrupted,
                VisitEnding.CalledOff,
                "the visit was called off before it ended");
        }
    }

    private async Task KeepAsync(BroadcastStream transport, LogoVisitResult visit, CancellationToken abort)
    {
        bool cameToNothing = TellIfItCameToNothing(transport, visit);
        LogosWritten written = await writer.WriteAsync(visit, abort);

        await visits.RecordAsync(
            transport.NetworkId,
            transport.TransportStreamId,
            visit.Outcome,
            clock.GetUtcNow().UtcDateTime,
            abort);

        if (cameToNothing)
        {
            return;
        }

        told.Cleared(VisitTrouble, StreamSubject.Of(transport.NetworkId, transport.TransportStreamId));
        logger.LogInformation(
            "A logo sweep of {NetworkId}-{TransportStreamId} ended as {Outcome} with {Pictures} picture(s)"
            + " for {Stations} station(s), and {NoPicture} station(s) that broadcast none.",
            transport.NetworkId.Value,
            transport.TransportStreamId.Value,
            visit.Outcome,
            written.Pictures,
            written.Stations,
            written.NoPicture);
    }

    private bool TellIfItCameToNothing(BroadcastStream transport, LogoVisitResult visit)
    {
        if (visit.Ending is VisitEnding.DriverUnreachable)
        {
            TellTheSweepStops(transport, visit);

            return true;
        }

        if (visit.Outcome is not (LogoVisitOutcome.NoLock or LogoVisitOutcome.Interrupted))
        {
            return false;
        }

        Guid subject = StreamSubject.Of(transport.NetworkId, transport.TransportStreamId);
        bool news = told.IsNews(VisitTrouble, subject, VisitStanding.Of(visit.Outcome, visit.Ending, visit.Cause));

        logger.Log(
            news ? LogLevel.Warning : LogLevel.Debug,
            visit.Cause,
            "A logo sweep of {NetworkId}-{TransportStreamId} ended as {Outcome}: {Reason}. It gathered {Pictures} picture(s) "
            + "and is tried again after {Retry}.",
            transport.NetworkId.Value,
            transport.TransportStreamId.Value,
            visit.Outcome,
            Clause.WithoutFullStop(visit.Reason ?? "the visit gave no reason"),
            visit.Logos.Count,
            visit.Outcome is LogoVisitOutcome.Interrupted ? settings.BetweenSweeps : settings.BeforeRetrying);

        return true;
    }

    private void TellIfTheDriverStartsVisitsAgain(LogoVisitResult visit)
    {
        if (visit.Ending is VisitEnding.DriverUnreachable or VisitEnding.CalledOff)
        {
            return;
        }

        if (told.Cleared(WalkTrouble, Guid.Empty))
        {
            logger.LogInformation(WalksGoOn);
        }
    }

    private void TellTheSweepStops(BroadcastStream transport, LogoVisitResult visit)
        => logger.Log(
            told.IsNews(WalkTrouble, Guid.Empty, VisitStanding.Of(visit.Outcome, visit.Ending, visit.Cause))
                ? LogLevel.Warning
                : LogLevel.Debug,
            visit.Cause,
            WalkStops,
            transport.NetworkId.Value,
            transport.TransportStreamId.Value,
            Clause.WithoutFullStop(visit.Reason ?? "the driver gave no reason"));
}
