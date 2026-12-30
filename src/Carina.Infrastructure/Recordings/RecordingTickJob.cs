using Carina.Domain.Events;
using Carina.Domain.Reservations;
using Carina.Infrastructure.Hosting;
using Carina.Infrastructure.Logs;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

using Puppis.Contracts;

namespace Carina.Infrastructure.Recordings;

public sealed class RecordingTickJob(
    IServiceScopeFactory scopes,
    RecordingSettings settings,
    IRecalculationNotice notices,
    IAppEventPublisher events,
    TimeProvider clock,
    ILogger<RecordingTickJob> logger) : BackgroundService
{
    private readonly JobRounds rounds = new(logger, clock, "A recording tick");

    private const string ARefusedStart = "a start that was refused";

    private readonly TroublesAlreadyTold refusals = new();

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        TimeSpan waiting = settings.BeforeFirstTick;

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

            waiting = settings.BetweenTicks;

            if (await rounds.RunAsync(async () => Report(Asked(await TickAsync(stoppingToken))), stoppingToken) is RoundEnd.Stopped)
            {
                break;
            }
        }
    }

    private async Task<RecordingRun> TickAsync(CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = scopes.CreateAsyncScope();

        return await scope.ServiceProvider.GetRequiredService<RecordingRound>().RunAsync(cancellationToken);
    }

    private RecordingRun Asked(RecordingRun run)
    {
        if (run.Started.Count > 0 || run.Stopped.Count > 0 || run.Followed.Count > 0)
        {
            events.Signal(AppEventName.Recordings);
        }

        if (run.Started.Count > 0)
        {
            notices.Nudge(RecalculationTrigger.RecordingStarted);
        }

        if (run.Stopped.Count > 0)
        {
            notices.Nudge(RecalculationTrigger.RecordingEnded);
        }

        if (run.Followed.Count > 0)
        {
            notices.Nudge(RecalculationTrigger.RecordingExtended);
        }

        bool reservationsMoved = run.Started.Count > 0
            || run.Followed.Count > 0
            || run.Refused.Count > 0
            || run.Retried.Count > 0
            || run.GaveUp.Count > 0;

        if (reservationsMoved)
        {
            events.Signal(AppEventName.Reservations);
        }

        return run;
    }

    private void Report(RecordingRun run)
    {
        if (run.Retried.Count > 0 || run.GaveUp.Count > 0)
        {
            logger.LogInformation(
                "A recording tick tried {Retried} failed start(s) again and gave up trying on {GaveUp}.",
                run.Retried.Count,
                run.GaveUp.Count);
        }

        if (run.HeldBack.Count > 0)
        {
            logger.LogDebug(
                "{HeldBack} reservation(s) tried ahead of their start did not start yet; the next tick tries again.",
                run.HeldBack.Count);
        }

        refusals.KeepOnly(
            ARefusedStart,
            run.DueToStart.Concat(run.Refused.Select(refusal => refusal.Reservation)).Select(due => due.Value).ToHashSet());

        foreach (RecordingRefusal refusal in run.Refused)
        {
            Tell(refusal);
        }

        if (run.Started.Count is 0 && run.Stopped.Count is 0 && run.Refused.Count is 0)
        {
            return;
        }

        logger.LogDebug(
            "A recording tick stopped {Stopped} recording(s) and started {Started}, and {Refused} reservation(s) "
            + "did not start; what the driver holds could not be confirmed either way for {Unconfirmed} of them.",
            run.Stopped.Count,
            run.Started.Count,
            run.Refused.Count,
            run.Unconfirmed.Count);
    }

    private void Tell(RecordingRefusal refusal)
    {
        if (refusal.Kind is RecordingRefusalKind.StartAbandoned)
        {
            return;
        }

        bool news = refusals.IsNews(
            ARefusedStart,
            refusal.Reservation.Value,
            $"{refusal.Kind}|{refusal.Refusal}|{refusal.Note}");

        logger.Log(
            news ? LogLevel.Warning : LogLevel.Debug,
            refusal.Cause,
            "Reservation {Reservation} was due and did not start: {Kind} ({Refusal}, {Note}); later ticks try "
            + "it again while its window is open, unless the retry rules give it up.",
            refusal.Reservation.Value,
            refusal.Kind,
            refusal.Refusal,
            refusal.Note);
    }
}
