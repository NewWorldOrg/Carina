using System.Globalization;
using System.Threading.Channels;

using Carina.Domain.Reservations;
using Carina.Domain.Rules;
using Carina.Infrastructure.Hosting;
using Carina.Infrastructure.Logs;
using Carina.Infrastructure.Rules;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Carina.Infrastructure.Reservations;

public sealed class ReservationRecalculationHostedService(
    IServiceScopeFactory scopes,
    RecalculationSettings settings,
    TimeProvider clock,
    ILogger<ReservationRecalculationHostedService> logger) : BackgroundService, IRecalculationNotice, IRecalculationPass
{
    private readonly JobRounds rounds = new(logger, clock, "A recalculation pass");

    private readonly JobRounds groupsStage = new(
        logger,
        clock,
        "Holding the reservations against the relayed and moved broadcasts",
        "they stay on the listings they had");

    private readonly JobRounds rulesStage = new(
        logger,
        clock,
        "Reading the rules against the guide",
        "the guide is read again from where it was last read up to, and what already stands is still settled on "
        + "the tuners");

    private readonly JobRounds guideStage = new(
        logger,
        clock,
        "Holding the reservations still ahead against the guide",
        "they keep the windows they already had");

    private readonly JobRounds outcomesStage = new(
        logger,
        clock,
        "Writing down what became of the reservations whose windows have closed",
        "they are read again, and what is settled on the tuners is not held up by it");

    private readonly JobRounds schedulingStage = new(
        logger,
        clock,
        "Settling the allocation",
        "the tuners keep what was settled before");

    private readonly Channel<byte> doorbell = Channel.CreateBounded<byte>(
        new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });

    private const string AnAllocationPutOff = "an allocation put off";

    private const string ReservationsTheRulesCouldNotMake = "reservations the rules could not make";

    private readonly HashSet<RecalculationTrigger> asked = [];
    private readonly Lock gate = new();
    private readonly TroublesAlreadyTold told = new();

    private int running;
    private long cursor;

    public void Nudge(RecalculationTrigger trigger)
    {
        if (RecalculationReaches.Of(trigger) is RecalculationReach.Nothing)
        {
            return;
        }

        lock (gate)
        {
            asked.Add(trigger);
        }

        doorbell.Writer.TryWrite(0);
    }

    public Task<RecalculationPass> RunAsync(CancellationToken cancellationToken)
        => PassAsync(null, cancellationToken);

    public Task<RecalculationPass> RunAsync(RecalculationTrigger asking, CancellationToken cancellationToken)
        => PassAsync(asking, cancellationToken);

    private async Task<RecalculationPass> PassAsync(
        RecalculationTrigger? asking,
        CancellationToken cancellationToken)
    {
        if (Interlocked.CompareExchange(ref running, 1, 0) is not 0)
        {
            if (asking is { } turnedAway)
            {
                Nudge(turnedAway);
            }

            return RecalculationPass.Refused(RecalculationRefusal.OneIsAlreadyRunning);
        }

        try
        {
            RecalculationTrigger[] answering;

            lock (gate)
            {
                if (asking is { } wanted)
                {
                    asked.Add(wanted);
                }

                answering = [.. asked.Order()];
                asked.Clear();
            }

            return answering.Length is 0
                ? RecalculationPass.Refused(RecalculationRefusal.NothingAsked)
                : await WalkedAsync(answering, RecalculationReaches.Widest(answering), cancellationToken);
        }
        finally
        {
            Interlocked.Exchange(ref running, 0);
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!await WaitedAsync(settings.BeforeFirstPass, stoppingToken))
        {
            return;
        }

        Nudge(RecalculationTrigger.AppStarted);

        while (!stoppingToken.IsCancellationRequested)
        {
            if (await rounds.RunAsync(async () => Told(await RunAsync(stoppingToken)), stoppingToken) is RoundEnd.Stopped)
            {
                break;
            }

            if (!await WaitAsync(settings.BetweenReconciliations, stoppingToken))
            {
                break;
            }
        }
    }

    private async Task<RecalculationPass> WalkedAsync(
        IReadOnlyList<RecalculationTrigger> answering,
        RecalculationReach reach,
        CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = scopes.CreateAsyncScope();

        var faults = new List<RecalculationFault>();
        BroadcastGroupRun? regrouped = null;

        if (reach is RecalculationReach.Increment or RecalculationReach.Everything)
        {
            try
            {
                regrouped = await scope.ServiceProvider
                    .GetRequiredService<BroadcastGroupService>()
                    .ReconcileAsync(cancellationToken);

                Tell(regrouped);
                groupsStage.Passed();
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception failure)
            {
                faults.Add(new RecalculationFault(RecalculationStage.Groups, failure.GetType().Name));
                groupsStage.Failed(failure);
            }
        }

        RuleApplicationRun? applied = null;

        if (reach is RecalculationReach.Increment or RecalculationReach.Everything)
        {
            try
            {
                RuleApplicationService applying =
                    scope.ServiceProvider.GetRequiredService<RuleApplicationService>();

                applied = reach is RecalculationReach.Everything
                    ? await applying.EverythingAsync(cancellationToken)
                    : await applying.SinceAsync(cursor, cancellationToken);

                cursor = applied.Revision;

                logger.LogDebug(
                    "Reading {Rules} rule(s) against {Programmes} programme(s) of the guide took {Milliseconds} ms "
                    + "in a pass that reached {Reach}.",
                    applied.Rules,
                    applied.Read,
                    applied.Took.TotalMilliseconds,
                    reach);

                Tell(applied);
                rulesStage.Passed();
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception failure)
            {
                faults.Add(new RecalculationFault(RecalculationStage.Rules, failure.GetType().Name));
                rulesStage.Failed(failure);
            }
        }

        GuideRun? reconciled = null;

        if (reach is RecalculationReach.Increment or RecalculationReach.Everything)
        {
            try
            {
                reconciled = await scope.ServiceProvider
                    .GetRequiredService<ReservationGuideService>()
                    .ReconcileAsync(cancellationToken);

                Tell(reconciled);
                guideStage.Passed();
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception failure)
            {
                faults.Add(new RecalculationFault(RecalculationStage.Guide, failure.GetType().Name));
                guideStage.Failed(failure);
            }
        }

        ReservationOutcomeRun? recorded = null;

        try
        {
            recorded = await scope.ServiceProvider
                .GetRequiredService<ReservationOutcomeService>()
                .RecordAsync(cancellationToken);

            Tell(recorded);
            outcomesStage.Passed();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception failure)
        {
            faults.Add(new RecalculationFault(RecalculationStage.Outcomes, failure.GetType().Name));
            outcomesStage.Failed(failure);
        }

        SchedulingRun? settled = null;

        try
        {
            settled = await scope.ServiceProvider
                .GetRequiredService<ReservationSchedulingService>()
                .RecalculateAsync(cancellationToken);

            Tell(settled);
            schedulingStage.Passed();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception failure)
        {
            faults.Add(new RecalculationFault(RecalculationStage.Scheduling, failure.GetType().Name));
            schedulingStage.Failed(failure);
        }

        return RecalculationPass.Of(answering, reach, cursor, applied, reconciled, recorded, settled, faults, regrouped);
    }

    private async Task<bool> WaitAsync(TimeSpan waiting, CancellationToken stoppingToken)
    {
        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        Task<bool> rung = RungAsync(linked.Token);
        Task<bool> due = WaitedAsync(waiting, linked.Token);

        await Task.WhenAny(rung, due);
        await linked.CancelAsync();
        await rung;

        if (await due)
        {
            Nudge(RecalculationTrigger.PeriodicReconciliation);
        }

        doorbell.Reader.TryRead(out _);

        return !stoppingToken.IsCancellationRequested;
    }

    private async Task<bool> RungAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await doorbell.Reader.WaitToReadAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    private async Task<bool> WaitedAsync(TimeSpan waiting, CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(waiting, clock, cancellationToken);

            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    private void Told(RecalculationPass pass)
    {
        if (!pass.Ran)
        {
            return;
        }

        logger.LogDebug(
            "A recalculation pass answering {Triggers} reached {Reach} and left the guide read to {Revision}: "
            + "{Made} reservation(s) made, {Withdrawn} withdrawn, {Followed} moved onto a broadcast that "
            + "shifted, {Cancelled} taken out because the broadcast is gone, {Recorded} written down as not "
            + "recorded, {Faults} stage(s) faulted.",
            string.Join(", ", pass.Answering),
            pass.Reach,
            pass.Revision,
            pass.Applied?.Made.Count ?? 0,
            pass.Applied?.Withdrawn.Count ?? 0,
            pass.Reconciled?.Followed.Count ?? 0,
            pass.Reconciled?.Cancelled.Count ?? 0,
            pass.Recorded?.Recorded.Count ?? 0,
            pass.Faults.Count);
    }

    private void Tell(BroadcastGroupRun regrouped)
    {
        foreach (ReservationId moved in regrouped.Retargeted)
        {
            logger.LogInformation(
                "Reservation {Reservation} was moved onto the listing its broadcast is announced under now.",
                moved.Value);
        }

        foreach (ReservationId aside in regrouped.SteppedAside)
        {
            logger.LogInformation(
                "Reservation {Reservation} was cancelled because another reservation holds the same broadcast.",
                aside.Value);
        }

        foreach (ReservationId placed in regrouped.Regrouped)
        {
            logger.LogInformation(
                "Reservation {Reservation} is held with a different group of listings, as the guide groups them now.",
                placed.Value);
        }

        foreach (Reservation beside in regrouped.Made)
        {
            logger.LogInformation(
                "Reservation {Reservation} was made beside a reservation of the same broadcast.",
                beside.Id.Value);
        }
    }

    private void Tell(RuleApplicationRun applied)
    {
        foreach (Rule off in applied.TurnedOff)
        {
            logger.LogWarning(
                "Rule {Rule} ({Name}) was switched off because its query could not be read.",
                off.Id.Value,
                off.Name);
        }

        foreach (Reservation made in applied.Made)
        {
            logger.LogInformation(
                "Reservation {Reservation} was made by rule {Rule}.",
                made.Id.Value,
                made.RuleId?.Value);
        }

        foreach (Reservation revived in applied.Revived)
        {
            logger.LogInformation(
                "Reservation {Reservation} was brought back because its programme is announced again.",
                revived.Id.Value);
        }

        foreach (Reservation withdrawn in applied.Withdrawn)
        {
            logger.LogInformation(
                "Reservation {Reservation} was withdrawn because rule {Rule} no longer takes its programme.",
                withdrawn.Id.Value,
                withdrawn.RuleId?.Value);
        }

        if (applied.Refused.Count > 0)
        {
            bool news = told.IsNews(
                ReservationsTheRulesCouldNotMake,
                Guid.Empty,
                applied.Refused.Count.ToString(CultureInfo.InvariantCulture));

            logger.Log(
                news ? LogLevel.Warning : LogLevel.Debug,
                "{Refused} reservation(s) the rules asked for were not made because the allocation could not be "
                + "settled; nothing was written for them.",
                applied.Refused.Count);
        }
    }

    private void Tell(GuideRun reconciled)
    {
        foreach (ReservationId followed in reconciled.Followed)
        {
            logger.LogInformation(
                "Reservation {Reservation} was moved to where the guide announces its programme now.",
                followed.Value);
        }

        foreach (ReservationId cancelled in reconciled.Cancelled)
        {
            logger.LogInformation(
                "Reservation {Reservation} was cancelled because the guide no longer announces its programme.",
                cancelled.Value);
        }
    }

    private void Tell(ReservationOutcomeRun recorded)
    {
        foreach (ReservationOutcomeRecord missed in recorded.Recorded)
        {
            logger.LogWarning(
                "Reservation {Reservation} was not recorded: {Kind}.",
                missed.Reservation.Value,
                missed.Kind);
        }
    }

    private void Tell(SchedulingRun settled)
    {
        if (settled.Settled)
        {
            told.Cleared(ReservationsTheRulesCouldNotMake, Guid.Empty);

            if (told.Cleared(AnAllocationPutOff, Guid.Empty))
            {
                logger.LogInformation("The allocation is settled again.");
            }

            return;
        }

        logger.Log(
            told.IsNews(AnAllocationPutOff, Guid.Empty, settled.Refusal.ToString()) ? LogLevel.Warning : LogLevel.Debug,
            "Settling the allocation was put off: {Refusal}; reservations keep the seats they had.",
            settled.Refusal);
    }
}
