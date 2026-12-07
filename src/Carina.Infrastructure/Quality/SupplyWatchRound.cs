using Carina.Domain.Channels;
using Carina.Domain.Driver;
using Carina.Domain.Events;
using Carina.Domain.Quality;
using Carina.Infrastructure.Recordings;

using Microsoft.Extensions.Logging;

using Puppis.Contracts;

namespace Carina.Infrastructure.Quality;

public sealed record SupplyWatchPass(SupplyStanding Standing, int Opened, int Notified, int Resolved)
{
    public bool SaysAnything => Opened > 0 || Notified > 0 || Resolved > 0;
}

public sealed class SupplyWatchRound(
    IQualityThresholdRepository thresholds,
    IQualityIncidentRepository incidents,
    IQualitySupplyReader supply,
    SupplyWatchDomainService watch,
    IQualityLedgerReader ledger,
    IQualitySignalReader signals,
    IDriverClient driver,
    ISupplyStandingBoard board,
    IAppEventPublisher events,
    TimeProvider clock,
    TroublesAlreadyTold told,
    ILogger<SupplyWatchRound> logger)
{
    private const string TunersNotSaid = "tuners-not-said";

    private const string NothingMoreSaid = "nothing more was said";

    private const string AnsweredWithoutSayingWhy = "the driver answered without saying why";

    public async Task<SupplyWatchPass> WatchAsync(CancellationToken cancellationToken)
    {
        DateTime now = clock.GetUtcNow().UtcDateTime;
        IReadOnlyList<QualityThresholdStanding> levels =
            QualityThresholdStanding.Over(await thresholds.ListAsync(cancellationToken), now);
        QualityThresholdStanding standing = levels.First(held => held.Key == QualityThresholdKey.SupplySilence);
        QualityThresholdStanding lockRate = levels.First(held => held.Key == QualityThresholdKey.LockRate);
        TimeSpan longest = TimeSpan.FromSeconds(standing.Setting.Current);

        List<SupplyReading> readings = [];

        readings.AddRange(await supply.ReadAsync(cancellationToken));

        (bool asked, IReadOnlyList<SupplyReading> tuners, IReadOnlyList<TunerTrouble> troubles) =
            await TunersAsync(now, cancellationToken);

        readings.AddRange(tuners);

        IReadOnlyList<SupplySilenceFinding> quiet = SupplyWatch.Quiet(readings, longest, now);
        IReadOnlyList<QualityIncident> unsettled = await incidents.ListUnsettledAsync(cancellationToken);
        SupplyWatchPlan plan = SupplyWatch.Plan(quiet, unsettled, Observed(asked));
        TunerTroubleWatchPlan troubled = asked
            ? TunerTroubleWatch.Plan(troubles, unsettled)
            : new TunerTroubleWatchPlan([], []);

        ThresholdBreachWatchPlan breached = ThresholdBreachWatch.Plan(
            await BreachesAsync(levels, ThresholdBreachWatch.CannotLock(asked, troubles, unsettled), now, cancellationToken),
            unsettled);

        int opened = await OpenAsync(plan.ToOpen, standing.Setting, now, cancellationToken)
            + await RestateAsync(troubled.ToOpen, lockRate.Setting, now, cancellationToken)
            + await OpenAsync(breached.ToOpen, now, cancellationToken);
        int resolved = await ResolveAsync(
            [.. plan.ToResolve, .. troubled.ToResolve, .. breached.ToResolve],
            now,
            cancellationToken);
        int notified = await NotifyAsync(now, cancellationToken);

        if (notified > 0 || resolved > 0)
        {
            events.Signal(AppEventName.Quality);
        }

        var pass = new SupplyWatchPass(
            SupplyStanding.Of(now, standing.Setting, asked, Supplies(readings, quiet)),
            opened,
            notified,
            resolved);

        board.Held(pass.Standing);
        Report(pass);

        return pass;
    }

    private static IReadOnlySet<SupplySilence> Observed(bool asked)
        => asked ? SupplySilences.Every : SupplySilences.TheLedgerAnswersFor;

    private static IReadOnlyList<SupplySilenceStanding> Supplies(
        IReadOnlyList<SupplyReading> readings,
        IReadOnlyList<SupplySilenceFinding> quiet)
        =>
        [
            .. Enum.GetValues<SupplySilence>().Select(silence => new SupplySilenceStanding(
                silence,
                readings.Count(reading => reading.Silence == silence),
                quiet.Count(finding => finding.Silence == silence))),
        ];

    private async Task<TunerReadings> TunersAsync(
        DateTime now,
        CancellationToken cancellationToken)
    {
        DriverCall<IReadOnlyList<TunerSnapshot>> asked = await driver.GetTunersAsync(cancellationToken);

        if (!asked.TryGetValue(out IReadOnlyList<TunerSnapshot>? tuners))
        {
            bool news = told.IsNews(TunersNotSaid, Guid.Empty, asked.Outcome.ToString());

            logger.Log(
                news ? LogLevel.Warning : LogLevel.Debug,
                news ? asked.Cause : null,
                "The driver would not say what tuners it holds ({Outcome}: {Reason}), so every signal sample "
                + "silence stays where the last pass that could see them left it until the driver answers.",
                asked.Outcome,
                asked.Failure ?? asked.Problem?.Title ?? AnsweredWithoutSayingWhy);

            return new TunerReadings(false, [], []);
        }

        if (told.Cleared(TunersNotSaid, Guid.Empty))
        {
            logger.LogInformation(
                "The driver says what tuners it holds again, so signal sample silences are watched again.");
        }

        return new TunerReadings(
            true,
            await watch.SignalSamplesAsync(tuners, now, cancellationToken),
            TunerTroubles.Of(tuners));
    }

    private async Task<int> OpenAsync(
        IReadOnlyList<SupplySilenceFinding> opening,
        Threshold applied,
        DateTime now,
        CancellationToken cancellationToken)
    {
        foreach (SupplySilenceFinding finding in opening)
        {
            QualityIncident incident = QualityIncident.WentQuiet(QualityIncidentId.New(), finding, applied, now);

            await incidents.AddAsync(incident, cancellationToken);
            Opened(incident);
        }

        return opening.Count;
    }

    private async Task<IReadOnlyList<ThresholdBreach>> BreachesAsync(
        IReadOnlyList<QualityThresholdStanding> levels,
        IReadOnlySet<string> cannotLock,
        DateTime now,
        CancellationToken cancellationToken)
    {
        QualityPeriod looked = QualityPeriod.Of(now - ThresholdBreachWatch.Looked, now, now)
                               ?? throw new InvalidOperationException(
                                   "The span a breach is looked for over is one a period can be read across.");

        IReadOnlyList<ThresholdBreach> byTuner = ThresholdBreachWatch.Received(
            await signals.FiguresAsync(looked, cancellationToken),
            levels,
            cannotLock);

        return
        [
            .. ThresholdBreachWatch.Recorded(
                await ledger.ReadAsync(looked, cancellationToken),
                QualityThresholdStanding.Bands(levels)),
            .. byTuner,
            .. ThresholdBreachWatch.ReceivedByChannel(
                await signals.ReceptionsAsync(looked, cancellationToken),
                levels,
                byTuner),
        ];
    }

    private async Task<int> OpenAsync(
        IReadOnlyList<ThresholdBreach> opening,
        DateTime now,
        CancellationToken cancellationToken)
    {
        foreach (ThresholdBreach breach in opening)
        {
            QualityIncident incident = ThresholdBreachWatch.Open(QualityIncidentId.New(), breach, now);

            await incidents.AddAsync(incident, cancellationToken);
            Opened(incident);
        }

        return opening.Count;
    }

    private async Task<int> RestateAsync(
        IReadOnlyList<TunerTrouble> troubles,
        Threshold applied,
        DateTime now,
        CancellationToken cancellationToken)
    {
        foreach (TunerTrouble trouble in troubles)
        {
            QualityIncident incident = TunerTroubleWatch.Restate(QualityIncidentId.New(), trouble, now, applied);

            await incidents.AddAsync(incident, cancellationToken);
            Opened(incident);
        }

        return troubles.Count;
    }

    private async Task<int> ResolveAsync(
        IReadOnlyList<QualityIncident> resolving,
        DateTime now,
        CancellationToken cancellationToken)
    {
        foreach (QualityIncident incident in resolving)
        {
            incident.Resolve(now);

            await incidents.SaveAsync(incident, cancellationToken);
            Cleared(incident, now);
        }

        return resolving.Count;
    }

    private async Task<int> NotifyAsync(DateTime now, CancellationToken cancellationToken)
    {
        IReadOnlyList<QualityIncident> unsettled = await incidents.ListUnsettledAsync(cancellationToken);
        int notified = 0;

        foreach (QualityIncident incident in unsettled.Where(incident => incident.AwaitsNotice))
        {
            incident.Notify(now);

            await incidents.SaveAsync(incident, cancellationToken);

            notified++;
        }

        return notified;
    }

    private void Opened(QualityIncident incident)
    {
        string detail = incident.Silence?.ToString() ?? incident.Classification ?? NothingMoreSaid;

        if (incident.Subject.Kind is QualitySubjectKind.Recording)
        {
            logger.LogWarning(
                "A quality incident opened against recording {Recording}: {Breached} read {Observed} against a "
                + "level of {Level} ({Detail}); it is told about once and clears when a later watch reads it back "
                + "within the level.",
                incident.Subject.Key,
                incident.Breached,
                incident.Observed,
                incident.Applied.Current,
                detail);

            return;
        }

        logger.LogWarning(
            "A quality incident opened against {SubjectKind} {Subject}: {Breached} read {Observed} against a "
            + "level of {Level} ({Detail}); it is told about once and clears when a later watch reads it back "
            + "within the level.",
            incident.Subject.Kind,
            incident.Subject.Key,
            incident.Breached,
            incident.Observed,
            incident.Applied.Current,
            detail);
    }

    private void Cleared(QualityIncident incident, DateTime now)
    {
        double seconds = (now - incident.DetectedAt).TotalSeconds;

        if (incident.Subject.Kind is QualitySubjectKind.Recording)
        {
            logger.LogInformation(
                "The quality incident against recording {Recording} ({Breached}) cleared {Seconds:0} second(s) "
                + "after it opened.",
                incident.Subject.Key,
                incident.Breached,
                seconds);

            return;
        }

        logger.LogInformation(
            "The quality incident against {SubjectKind} {Subject} ({Breached}) cleared {Seconds:0} second(s) "
            + "after it opened.",
            incident.Subject.Kind,
            incident.Subject.Key,
            incident.Breached,
            seconds);
    }

    private void Report(SupplyWatchPass pass)
    {
        if (!pass.SaysAnything)
        {
            return;
        }

        logger.LogDebug(
            "A supply watch held {Seconds}s of quiet against {Watched} supply reading(s): {Opened} went quiet, "
            + "were said by the driver to be in trouble or read beyond a level, {Notified} were told about, and "
            + "{Resolved} cleared.",
            pass.Standing.Applied.Current,
            pass.Standing.Supplies.Sum(supply => supply.Watched),
            pass.Opened,
            pass.Notified,
            pass.Resolved);
    }

    private sealed record TunerReadings(
        bool Asked,
        IReadOnlyList<SupplyReading> Readings,
        IReadOnlyList<TunerTrouble> Troubles);
}
