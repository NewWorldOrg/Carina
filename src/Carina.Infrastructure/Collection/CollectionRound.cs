using Carina.Domain.Channels;
using Carina.Domain.Events;
using Carina.Domain.Programmes;
using Carina.Infrastructure.Logs;

using Microsoft.Extensions.Logging;

using Puppis.Contracts;

namespace Carina.Infrastructure.Collection;

public sealed record RoundResult(int Visited, int Gathered, int CameBackShort, int TurnedAway = 0)
{
    public int Interrupted { get; init; }

    public long UnreadablePackets { get; init; }

    public int RejectedSections { get; init; }

    public int RejectedTables { get; init; }

    public RoundResult With(RoundResult other)
    {
        ArgumentNullException.ThrowIfNull(other);

        return new RoundResult(
            Visited + other.Visited,
            Gathered + other.Gathered,
            CameBackShort + other.CameBackShort,
            TurnedAway + other.TurnedAway)
        {
            Interrupted = Interrupted + other.Interrupted,
            UnreadablePackets = UnreadablePackets + other.UnreadablePackets,
            RejectedSections = RejectedSections + other.RejectedSections,
            RejectedTables = RejectedTables + other.RejectedTables,
        };
    }
}

public sealed class CollectionRound(
    IStreamVisitRepository visits,
    IProgrammeRepository programmes,
    StreamVisitor visitor,
    RescanNoticeBoard rescans,
    ITuneFailureReporter tuning,
    IAppEventPublisher events,
    CollectionSettings settings,
    TimeProvider clock,
    TroublesAlreadyTold told,
    ILogger<CollectionRound> logger)
{
    public const string VisitTrouble = "guide-visit";

    public const string WalkTrouble = "guide-walk";

    public const string WalkStops =
        "The driver could not be reached to start a guide visit of {NetworkId}-{TransportStreamId} ({Detail}); "
        + "this walk stops here, the streams after it wait for the next sweep, and this is not written again "
        + "until the driver starts a visit.";

    public const string WalksGoOn = "The driver starts guide visits again.";

    public async Task<RoundResult> WalkAsync(
        IReadOnlyList<BroadcastStream> streams,
        CancellationToken interruption,
        CancellationToken abort,
        bool hurried = false)
    {
        ArgumentNullException.ThrowIfNull(streams);

        using CancellationTokenSource walking = CancellationTokenSource.CreateLinkedTokenSource(
            interruption,
            abort);
        DateTime now = clock.GetUtcNow().UtcDateTime;
        IReadOnlyList<PlannedVisit> plan = CollectionPlan.Of(
            await CoverageAsync(streams, abort),
            now,
            settings.RevisitsBelow,
            hurried);
        IReadOnlyList<BroadcastStream> waiting =
        [
            .. plan
                .Select(planned => streams.FirstOrDefault(stream =>
                    stream.NetworkId.Equals(planned.NetworkId)
                    && stream.TransportStreamId.Equals(planned.TransportStreamId)))
                .OfType<BroadcastStream>(),
        ];
        var turnedAway = new List<TurnedAway>();
        var walked = new RoundResult(0, 0, 0);

        if (!hurried)
        {
            told.KeepOnly(
                VisitTrouble,
                streams.Select(stream => StreamSubject.Of(stream.NetworkId, stream.TransportStreamId)).ToHashSet());
        }

        for (int attempt = 1; waiting.Count > 0; attempt++)
        {
            Pass pass = await PassAsync(waiting, turnedAway, hurried, interruption, walking.Token, abort);

            walked = walked.With(pass.Counted);

            if (pass.TheWalkIsOver
                || turnedAway.Count == 0
                || attempt >= settings.WhenTunersAreFull.FailureCeiling
                || !await WaitedForATunerAsync(attempt, walking.Token, abort))
            {
                break;
            }

            waiting = [.. turnedAway.Select(refused => refused.Stream)];
        }

        foreach (TurnedAway refused in turnedAway)
        {
            await RecordAsync(refused.Stream, refused.Visit, refused.Took, abort);
        }

        if (turnedAway.Count > 0)
        {
            logger.LogInformation(
                "Every tuner stayed busy for {TurnedAway} stream(s); they wait for the next sweep.",
                turnedAway.Count);
        }

        return walked with { TurnedAway = turnedAway.Count };
    }

    private async Task<Pass> PassAsync(
        IReadOnlyList<BroadcastStream> waiting,
        List<TurnedAway> turnedAway,
        bool hurried,
        CancellationToken interruption,
        CancellationToken walking,
        CancellationToken abort)
    {
        var counted = new RoundResult(0, 0, 0);

        foreach (BroadcastStream stream in waiting)
        {
            abort.ThrowIfCancellationRequested();

            long began = clock.GetTimestamp();
            VisitResult? visit = await VisitAsync(stream, hurried, began, interruption, walking, abort);

            turnedAway.RemoveAll(refused => ReferenceEquals(refused.Stream, stream));

            if (visit is null)
            {
                return new Pass(counted, TheWalkIsOver: true);
            }

            TellIfTheDriverStartsVisitsAgain(visit);

            if (visit.WorthWaitingOut)
            {
                turnedAway.Add(new TurnedAway(stream, visit, clock.GetElapsedTime(began)));

                continue;
            }

            counted = counted.With(Counted(visit));

            try
            {
                await SettleAsync(stream, visit, clock.GetElapsedTime(began), abort);
            }
            finally
            {
                Tell(stream, visit);
            }

            if (visit.Ending is VisitEnding.WritingRanOutOfTime or VisitEnding.DriverUnreachable)
            {
                return new Pass(counted, TheWalkIsOver: true);
            }
        }

        return new Pass(counted, TheWalkIsOver: false);
    }

    private static RoundResult Counted(VisitResult visit)
        => new(1, Gathers(visit.Outcome) ? 1 : 0, CameBackShort(visit.Outcome) ? 1 : 0)
        {
            Interrupted = visit.Outcome is VisitOutcome.Interrupted ? 1 : 0,
            UnreadablePackets = visit.UnreadablePackets,
            RejectedSections = visit.RejectedSections,
            RejectedTables = visit.RejectedTables,
        };

    private static bool Gathers(VisitOutcome outcome)
        => outcome is VisitOutcome.Complete or VisitOutcome.BasicOnly;

    private static bool CameBackShort(VisitOutcome outcome)
        => outcome is VisitOutcome.Incomplete or VisitOutcome.NoLock or VisitOutcome.NoBytes;

    private void TellIfTheDriverStartsVisitsAgain(VisitResult visit)
    {
        if (visit.Ending is VisitEnding.DriverUnreachable || visit.Thrown is not null)
        {
            return;
        }

        if (told.Cleared(WalkTrouble, Guid.Empty))
        {
            logger.LogInformation(WalksGoOn);
        }
    }

    private void TellTheWalkStops(BroadcastStream stream, VisitResult visit)
        => logger.Log(
            told.IsNews(WalkTrouble, Guid.Empty, VisitStanding.Of(visit.Outcome, visit.Ending, visit.Cause))
                ? LogLevel.Warning
                : LogLevel.Debug,
            visit.Cause,
            WalkStops,
            stream.NetworkId.Value,
            stream.TransportStreamId.Value,
            Clause.WithoutFullStop(visit.Detail ?? "the driver gave no reason"));

    private void Tell(BroadcastStream stream, VisitResult visit)
    {
        if (visit.Ending is VisitEnding.DriverUnreachable)
        {
            TellTheWalkStops(stream, visit);

            return;
        }

        Guid subject = StreamSubject.Of(stream.NetworkId, stream.TransportStreamId);

        if (Gathers(visit.Outcome))
        {
            if (told.Cleared(VisitTrouble, subject))
            {
                logger.LogInformation(
                    "Visiting {NetworkId}-{TransportStreamId} gives a guide again.",
                    stream.NetworkId.Value,
                    stream.TransportStreamId.Value);
            }

            return;
        }

        if (visit.Thrown is { } thrown)
        {
            logger.Log(
                told.IsNews(VisitTrouble, subject, $"threw {thrown.GetType().FullName}") ? LogLevel.Error : LogLevel.Debug,
                thrown,
                "Visiting {NetworkId}-{TransportStreamId} failed; the walk carries on and the stream is tried again on a later sweep.",
                stream.NetworkId.Value,
                stream.TransportStreamId.Value);

            return;
        }

        bool endsTheWalk = visit.Ending is VisitEnding.WritingRanOutOfTime;
        string reason = Clause.WithoutFullStop(visit.Detail ?? "the visit gave no reason");
        string detail = endsTheWalk
            ? $"{reason}, so the rest of this walk is given up and the next sweep starts over"
            : reason;
        bool news = told.IsNews(VisitTrouble, subject, VisitStanding.Of(visit.Outcome, visit.Ending, visit.Cause));

        logger.Log(
            news || endsTheWalk ? LogLevel.Warning : LogLevel.Debug,
            visit.Cause,
            "Visiting {NetworkId}-{TransportStreamId} ended as {Outcome}: {Detail}. {UnreadablePackets} packet(s) could not "
            + "be read, and {RejectedSections} section(s) and {RejectedTables} table(s) were thrown away. It is tried again "
            + "on a later sweep.",
            stream.NetworkId.Value,
            stream.TransportStreamId.Value,
            visit.Outcome,
            detail,
            visit.UnreadablePackets,
            visit.RejectedSections,
            visit.RejectedTables);
    }

    private async Task SettleAsync(BroadcastStream stream, VisitResult visit, TimeSpan took, CancellationToken abort)
    {
        if (visit.Written.Discarded > 0 || visit.Written.Clamped > 0)
        {
            logger.LogInformation(
                "Visiting {NetworkId}-{TransportStreamId} threw away {Discarded} event(s) that could not be taken "
                + "and cut {Clamped} programme(s) to the length kept.",
                stream.NetworkId.Value,
                stream.TransportStreamId.Value,
                visit.Written.Discarded,
                visit.Written.Clamped);
        }

        NoticeWhatTheStreamDeclared(stream, visit);

        await TellTheTunerWhatHappenedAsync(stream, visit.Outcome, abort);
        await RecordAsync(stream, visit, took, abort);
    }

    private async Task<bool> WaitedForATunerAsync(int attempt, CancellationToken walking, CancellationToken abort)
    {
        try
        {
            await Task.Delay(settings.WhenTunersAreFull.DelayAfter(attempt), clock, walking);

            return true;
        }
        catch (OperationCanceledException) when (!abort.IsCancellationRequested)
        {
            logger.LogWarning("The driver went away while the walk waited for a tuner; the rest of this walk is given up.");

            return false;
        }
    }

    private async Task TellTheTunerWhatHappenedAsync(
        BroadcastStream stream,
        VisitOutcome outcome,
        CancellationToken abort)
    {
        if (stream.TunedWith is not { } candidateChannelId)
        {
            return;
        }

        DateTime at = clock.GetUtcNow().UtcDateTime;

        switch (CollectionBackOff.ReportToTheTuner(outcome))
        {
            case TunerReport.Failed:
                await tuning.ReportFailureAsync(candidateChannelId, at, abort);

                break;
            case TunerReport.Reached:
                await tuning.ReportReachedAsync(candidateChannelId, at, abort);

                break;
        }
    }

    private void NoticeWhatTheStreamDeclared(BroadcastStream stream, VisitResult visit)
    {
        ServiceId[] declared =
        [
            .. visit.Descriptions
                .Where(description => description.IsActualStream
                    && description.TransportStreamId == stream.TransportStreamId.Value)
                .SelectMany(description => description.Services)
                .Select(service => new ServiceId(service.ServiceId)),
        ];

        if (declared.Length == 0)
        {
            return;
        }

        rescans.Post(RescanHints.Between(
            stream.NetworkId,
            stream.TransportStreamId,
            declared,
            stream.Services));
    }

    private async Task<VisitResult?> VisitAsync(
        BroadcastStream stream,
        bool hurried,
        long began,
        CancellationToken interruption,
        CancellationToken walking,
        CancellationToken abort)
    {
        try
        {
            return await visitor.VisitAsync(stream.Tuning, hurried, walking);
        }
        catch (OperationCanceledException) when (interruption.IsCancellationRequested && !abort.IsCancellationRequested)
        {
            await RecordAsync(
                stream,
                new VisitResult(VisitOutcome.Interrupted, new ProgrammesWritten(0, 0, 0), null),
                clock.GetElapsedTime(began),
                abort);
            logger.LogWarning(
                "The driver went away mid-walk; {NetworkId}-{TransportStreamId} is recorded as interrupted and the "
                + "rest of this walk is given up.",
                stream.NetworkId.Value,
                stream.TransportStreamId.Value);

            return null;
        }
        catch (Exception failure) when (!abort.IsCancellationRequested || failure is not OperationCanceledException)
        {
            return new VisitResult(VisitOutcome.Interrupted, new ProgrammesWritten(0, 0, 0), null)
            {
                Thrown = failure,
            };
        }
    }

    private async Task RecordAsync(
        BroadcastStream stream,
        VisitResult visit,
        TimeSpan took,
        CancellationToken abort)
    {
        DateTime at = clock.GetUtcNow().UtcDateTime;
        IReadOnlyList<VisitTally> counted = TallyOf(stream, visit);
        bool reached = counted.Count > 0 && await ReachedTheGoalAsync(stream, at, abort);
        StreamVisit? held = await visits.FindAsync(stream.NetworkId, stream.TransportStreamId, abort);

        await visits.SaveAsync(Written(stream, held, visit, at, took, counted, reached), abort);
        events.Signal(AppEventName.EpgCollection);
    }

    private static StreamVisit Written(
        BroadcastStream stream,
        StreamVisit? held,
        VisitResult visit,
        DateTime at,
        TimeSpan took,
        IReadOnlyList<VisitTally> counted,
        bool reached)
    {
        if (held is null)
        {
            return visit.WorthWaitingOut
                ? StreamVisit.TurnedAway(stream.NetworkId, stream.TransportStreamId, at, took)
                : StreamVisit.Visited(stream.NetworkId, stream.TransportStreamId, visit.Outcome, at, took, counted, reached);
        }

        if (visit.WorthWaitingOut)
        {
            held.TurnedAway(at, took);
        }
        else
        {
            held.Visited(visit.Outcome, at, took, counted, reached);
        }

        return held;
    }

    private async Task<bool> ReachedTheGoalAsync(BroadcastStream stream, DateTime at, CancellationToken abort)
    {
        var coveredUntil = new List<DateTime?>(stream.Services.Count);

        foreach (ServiceId service in stream.Services)
        {
            coveredUntil.Add(await programmes.CoveredUntilAsync(
                stream.NetworkId.Value,
                service.Value,
                abort));
        }

        return GuideCoverage.IsMetByEveryServiceHoldingAGuide(coveredUntil, at, settings.WantedCoverage);
    }

    private static IReadOnlyList<VisitTally> TallyOf(BroadcastStream stream, VisitResult visit)
        =>
        [
            .. visit.Tally
                .Where(counted => counted.Service.NetworkId == stream.NetworkId.Value
                    && counted.Service.TransportStreamId == stream.TransportStreamId.Value)
                .Select(counted => VisitTally.Rehydrate(
                    stream.NetworkId,
                    stream.TransportStreamId,
                    new ServiceId(counted.Service.ServiceId),
                    counted.TableId,
                    counted.LastTableId,
                    counted.SegmentsDeclared,
                    counted.SegmentsHeard,
                    counted.SectionsDeclared,
                    counted.SectionsHeard,
                    counted.VersionChanges)),
        ];

    private sealed record TurnedAway(BroadcastStream Stream, VisitResult Visit, TimeSpan Took);

    private sealed record Pass(RoundResult Counted, bool TheWalkIsOver);

    private async Task<IReadOnlyList<StreamCoverage>> CoverageAsync(
        IReadOnlyList<BroadcastStream> streams,
        CancellationToken abort)
    {
        IReadOnlyList<StreamVisit> known = await visits.ListAsync(abort);
        var coverage = new List<StreamCoverage>(streams.Count);

        foreach (BroadcastStream stream in streams)
        {
            StreamVisit? visit = known.FirstOrDefault(candidate =>
                candidate.NetworkId.Equals(stream.NetworkId)
                && candidate.TransportStreamId.Equals(stream.TransportStreamId));
            bool everGathered = visit?.LastCompletedAt is not null;
            var services = new List<ServiceCoverage>(stream.Services.Count);

            foreach (ServiceId service in stream.Services)
            {
                DateTime? until = await programmes.CoveredUntilAsync(
                    stream.NetworkId.Value,
                    service.Value,
                    abort);

                services.Add(new ServiceCoverage(service, until, everGathered));
            }

            coverage.Add(new StreamCoverage(
                stream.NetworkId,
                stream.TransportStreamId,
                services,
                visit?.LastCompletedAt,
                visit is null ? null : CollectionBackOff.NotBefore(visit, settings)));
        }

        return coverage;
    }
}
