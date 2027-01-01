using System.Data.Common;

using Carina.Domain.Base;
using Carina.Domain.Channels;
using Carina.Domain.Driver;
using Carina.Domain.Programmes;
using Carina.Domain.Recordings;
using Carina.Domain.Reservations;
using Carina.Infrastructure.Collection;
using Carina.Infrastructure.Logs;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

using Puppis.Contracts;

namespace Carina.Infrastructure.Recordings;

public enum RecordingRefusalKind
{
    TuningRefused = 1,

    ClaimLostToAnother = 2,

    TunerContended = 3,

    DriverRefused = 4,

    DriverUnreachable = 5,

    StartAbandoned = 6,

    NoDiskInUse = 7,
}

public sealed record RecordingRefusal(
    ReservationId Reservation,
    RecordingRefusalKind Kind,
    TuningRefusal Refusal,
    string Note)
{
    public RecordingStartFailure? Reported { get; init; }

    public DiskPassedOver? Disk { get; init; }

    public CandidateChannelId? TunedWith { get; init; }

    public IReadOnlyList<Guid> RecordedInstead { get; init; } = [];

    public Exception? Cause { get; init; }
}

public sealed record RecordingRun(
    IReadOnlyList<RecordingId> Started,
    IReadOnlyList<RecordingId> Stopped,
    IReadOnlyList<RecordingId> Unconfirmed,
    IReadOnlyList<RecordingRefusal> Refused)
{
    public IReadOnlyList<RecordingFollowed> Followed { get; init; } = [];

    public IReadOnlyList<ReservationId> Retried { get; init; } = [];

    public IReadOnlyList<ReservationId> GaveUp { get; init; } = [];

    public IReadOnlyList<ReservationId> HeldBack { get; init; } = [];

    public IReadOnlyList<ReservationId> DueToStart { get; init; } = [];
}

public sealed class RecordingRound(
    IReservationRecordingContract reservations,
    IRecordingRepository recordings,
    IAnnouncedProgrammes programmes,
    IServiceTuningDirectory directory,
    IRecordingDiskRepository diskRows,
    DiskPrecheckService disks,
    IDriverClient driver,
    ProgramExtensionFollower follower,
    RecordingRefusalReporter reporter,
    RecordingRetries retries,
    RecordingSettings settings,
    TimeProvider clock,
    TroublesAlreadyTold told,
    ILogger<RecordingRound> logger)
{
    public const string WindowClosed = "the window this recording was promised has closed";

    public const string StartAbandoned = "the ledger would not take the row this session belongs to";

    private const string ClaimHeldElsewhere = "another recorder holds the claim on this reservation";

    private const string NothingSaidWhy = "the driver said nothing about why";

    private const string TunerNotNamed = "one the driver did not name";

    private const string AStartThatFailed = "a start that failed";

    private const string ATickThatFailedForIt = "a tick that failed for it";

    private const string AStopNotTaken = "a stop the driver did not take";

    private const string ADiskThatRefused = "a disk that would not take a start";

    private const string NoDiskWasInUse = "no disk is in use for new recordings";

    private enum SessionStanding
    {
        Standing = 1,

        NothingStarted = 2,

        Unknowable = 3,
    }

    public async Task<RecordingRun> RunAsync(CancellationToken cancellationToken)
    {
        DateTime now = clock.GetUtcNow().UtcDateTime;
        List<Recording> running = [.. await recordings.ListInFlightAsync(cancellationToken)];
        IReadOnlyList<RecordingTick> due = await reservations.DueAtAsync(
            now,
            settings.StartingAhead,
            cancellationToken);

        told.KeepOnly(AStartThatFailed, due.Select(tick => tick.Id.Value).ToHashSet());
        told.KeepOnly(ATickThatFailedForIt, due.Select(tick => tick.Id.Value).ToHashSet());
        told.KeepOnly(AStopNotTaken, running.Select(recording => recording.Id.Value).ToHashSet());
        told.KeepOnly(ADiskThatRefused, due.Select(tick => tick.Id.Value).ToHashSet());
        disks.KeepOnly(due.Where(tick => !tick.InFlight).Select(tick => tick.Id.Value).ToHashSet());

        IReadOnlyList<RecordingFollowed> followed = await follower.FollowAsync(
            running,
            due,
            now,
            cancellationToken);
        IReadOnlyList<RecordingId> stopped = await StopAsync(running, now, cancellationToken);
        Starting starting = await StartAsync(due, running, now, cancellationToken);

        await reporter.ReportAsync(starting.Refused, now, cancellationToken);

        return new RecordingRun(starting.Started, stopped, starting.Unconfirmed, starting.Refused)
        {
            Followed = followed,
            Retried = starting.Retried,
            GaveUp = starting.GaveUp,
            HeldBack = starting.HeldBack,
            DueToStart = [.. due.Where(tick => !tick.InFlight).Select(tick => tick.Id)],
        };
    }

    private async Task<IReadOnlyList<RecordingId>> StopAsync(
        List<Recording> running,
        DateTime now,
        CancellationToken cancellationToken)
    {
        List<RecordingId> stopped = [];

        foreach (Recording recording in running.ToList())
        {
            if (!recording.IsDueToStop(now))
            {
                continue;
            }

            DriverCall<SessionSnapshot> answer = await driver.StopSessionAsync(
                RecordingSessions.Named(recording.Id),
                WindowClosed,
                cancellationToken);

            if (answer.Outcome is not DriverCallOutcome.Reached)
            {
                StopNotTaken(recording, answer);

                continue;
            }

            recording.Abort(now);

            await recordings.SaveAsync(recording, cancellationToken);

            running.Remove(recording);
            stopped.Add(recording.Id);
            told.Cleared(AStopNotTaken, recording.Id.Value);

            logger.LogInformation(
                "Recording {Recording} was asked to stop because its window closed.",
                recording.Id.Wire);
        }

        return stopped;
    }

    private void StopNotTaken(Recording recording, DriverCall<SessionSnapshot> answer)
    {
        string reason = Why(answer);

        logger.Log(
            told.IsNews(AStopNotTaken, recording.Id.Value, $"{answer.Outcome}: {reason}") ? LogLevel.Warning : LogLevel.Debug,
            answer.Cause,
            "Recording {Recording} is past its window and the driver did not take the request to stop it "
            + "({Outcome}: {Reason}); the next tick asks again.",
            recording.Id.Wire,
            answer.Outcome,
            reason);
    }

    private static string Why(DriverCall<SessionSnapshot> answer)
        => answer.Problem?.Title ?? answer.Failure ?? NothingSaidWhy;

    private async Task<Starting> StartAsync(
        IReadOnlyList<RecordingTick> reservationsDue,
        List<Recording> running,
        DateTime now,
        CancellationToken cancellationToken)
    {
        var starting = new Starting();

        foreach (RecordingTick due in reservationsDue)
        {
            try
            {
                await StartOneAsync(due, running, starting, now, cancellationToken);
            }
            catch (Exception failure) when (failure is not OperationCanceledException)
            {
                TickFailedFor(due.Id, failure);
            }
        }

        return starting;
    }

    private async Task StartOneAsync(
        RecordingTick due,
        List<Recording> running,
        Starting starting,
        DateTime now,
        CancellationToken cancellationToken)
    {
        if (due.InFlight)
        {
            return;
        }

        TuningResolution resolution = await directory.ResolveTuningAsync(
            due.NetworkId,
            due.ServiceId,
            cancellationToken);

        if (resolution.Tuning is not { } tuning)
        {
            if (due.IsStillAhead(now))
            {
                starting.HeldBack.Add(due.Id);

                return;
            }

            starting.Refused.Add(new RecordingRefusal(
                due.Id,
                RecordingRefusalKind.TuningRefused,
                resolution.Refusal,
                resolution.Refusal.ToString()));

            return;
        }

        RetryHistory? history = await retries.HistoryAsync(due.Id, cancellationToken);

        if (history is not null
            && !await TryingAgainAsync(due, history, resolution, running, starting, now, cancellationToken))
        {
            return;
        }

        if (!await reservations.ClaimAsync(due.Id, now, cancellationToken))
        {
            starting.Refused.Add(new RecordingRefusal(
                due.Id,
                RecordingRefusalKind.ClaimLostToAnother,
                TuningRefusal.None,
                ClaimHeldElsewhere));

            return;
        }

        int startedBefore = starting.Started.Count;
        int refusedBefore = starting.Refused.Count;
        int heldBackBefore = starting.HeldBack.Count;

        await ClaimedAsync(
            due,
            tuning,
            resolution.CandidateChannelId,
            running,
            starting,
            now,
            cancellationToken);

        if (history is not null
            && starting.HeldBack.Count == heldBackBefore
            && !NoDiskTookIt(starting, refusedBefore))
        {
            await retries.TriedAsync(
                due.Id,
                WhatCameOf(starting, startedBefore, refusedBefore),
                now,
                cancellationToken);

            starting.Retried.Add(due.Id);
        }
    }

    private async Task<bool> TryingAgainAsync(
        RecordingTick due,
        RetryHistory history,
        TuningResolution resolution,
        List<Recording> running,
        Starting starting,
        DateTime now,
        CancellationToken cancellationToken)
    {
        if (history.GivenUp)
        {
            return false;
        }

        RetryVerdict verdict = await retries.WeighAsync(
            due,
            history,
            resolution,
            [.. running.Select(OnItsDisk)],
            now,
            cancellationToken);

        if (verdict.Move is RetryMove.GiveUp)
        {
            starting.GaveUp.Add(due.Id);
        }

        return verdict.Move is RetryMove.Retry;
    }

    private async Task ClaimedAsync(
        RecordingTick due,
        TuningParameters tuning,
        CandidateChannelId? tunedWith,
        List<Recording> running,
        Starting starting,
        DateTime now,
        CancellationToken cancellationToken)
    {
        RecordingId id = RecordingId.New();
        SessionId? issued = null;

        try
        {
            RecordingWindow window = RecordingWindow.Promised(
                due.EffectiveStartAt,
                due.EffectiveEndAt,
                settings.TuningLead);
            TuneParams tune = tuning.Typed();

            RecordingPlacement placement = await disks.ForAStartAsync(
                due.Id,
                await diskRows.ListAsync(cancellationToken),
                new RecordingDemand(tune.Kind, window.Start, window.End),
                [.. running.Select(OnItsDisk)],
                now,
                cancellationToken);

            ProgrammeSnapshot snapshot = await SoundedAsync(due, cancellationToken);

            issued = RecordingSessions.Named(id);

            StartTried tried = await StartOnTheFirstDiskThatTakesItAsync(due, id, tune, placement, cancellationToken);

            if (tried.Standing is SessionStanding.NothingStarted
                || tried.On is not { } on
                || tried.Answer is not { } answer)
            {
                issued = null;

                await reservations.ReleaseAsync(due.Id, now, CancellationToken.None);

                if (due.IsStillAhead(now))
                {
                    starting.HeldBack.Add(due.Id);

                    return;
                }

                starting.Refused.Add(Refusal(due.Id, tried.Answer, tunedWith, running));

                return;
            }

            Recording recording = Recording.Begin(
                id,
                due.Id,
                due.Programme,
                on.Root,
                RecordingFileName.For(id, RecordingSettings.FileExtension),
                window.Start,
                window.End,
                snapshot,
                due.BroadcastGroupKey,
                due.BroadcastGroupRole,
                now,
                tried.Session?.DeviceId is { Length: > 0 } named ? new TunerDeviceId(named) : null,
                due.EncodeWhenRecorded);

            recording.Prechecked(on.Verdict, now);

            DiskPassedOver? offTheFixedDisk = placement.WhyNotOnTheFixedDisk(on.Root, tried.FixedRefused);

            if (offTheFixedDisk is not null)
            {
                recording.Note(RecordingPlacement.KeptOffTheFixedDisk(offTheFixedDisk.Value, now));
            }

            await recordings.AddAsync(recording, cancellationToken);

            running.Add(recording);
            starting.Started.Add(id);
            told.Cleared(AStartThatFailed, due.Id.Value);
            told.Cleared(ADiskThatRefused, due.Id.Value);
            disks.Started(due.Id);

            if (tried.Standing is SessionStanding.Unknowable)
            {
                starting.Unconfirmed.Add(id);

                logger.LogWarning(
                    answer.Cause,
                    "Recording {Recording} was written down for reservation {Reservation} though the driver could "
                    + "not be asked whether its session stands ({Reason}); the watch reads what the driver holds "
                    + "and settles it.",
                    id.Wire,
                    due.Id.Value,
                    Why(answer));

                return;
            }

            logger.LogInformation(
                "Recording {Recording} started for reservation {Reservation} on tuner {Tuner}, to run until "
                + "{EndsAt:O} and be kept on {Disk}.",
                id.Wire,
                due.Id.Value,
                recording.TunerDeviceId?.Value ?? TunerNotNamed,
                recording.ExpectedWindowEnd,
                recording.OutputRoot.Value);

            if (offTheFixedDisk is { } because)
            {
                logger.LogWarning(
                    "Recording {Recording} of reservation {Reservation} is kept on {Disk} and not on the fixed disk "
                    + "{Fixed}, which was passed over as {Reason}.",
                    id.Wire,
                    due.Id.Value,
                    recording.OutputRoot.Value,
                    placement.Fixed?.Value,
                    because);
            }
        }
        catch (Exception failure)
        {
            if (failure is not OperationCanceledException)
            {
                StartFailed(due.Id, failure);
            }

            bool abandoned = await AbandonAsync(due.Id, issued, now);

            if (!abandoned)
            {
                starting.Unconfirmed.Add(id);
            }

            if (failure is OperationCanceledException)
            {
                throw;
            }

            if (abandoned && due.IsStillAhead(now))
            {
                starting.HeldBack.Add(due.Id);

                return;
            }

            starting.Refused.Add(new RecordingRefusal(
                due.Id,
                RecordingRefusalKind.StartAbandoned,
                TuningRefusal.None,
                failure.GetType().Name));
        }
    }

    private async Task<StartTried> StartOnTheFirstDiskThatTakesItAsync(
        RecordingTick due,
        RecordingId id,
        TuneParams tune,
        RecordingPlacement placement,
        CancellationToken cancellationToken)
    {
        StartTried tried = StartTried.Nowhere;

        foreach (PlacedDisk disk in placement.InOrder)
        {
            DriverCall<SessionSnapshot> answer = await driver.StartSessionAsync(
                Request(id, tune, due.EffectiveEndAt, disk.Root),
                cancellationToken);
            (SessionStanding standing, SessionSnapshot? session) = await StandingAsync(
                answer,
                RecordingSessions.Named(id),
                cancellationToken);

            tried = tried with { Standing = standing, Session = session, Answer = answer, On = disk };

            if (standing is not SessionStanding.NothingStarted)
            {
                return tried;
            }

            if (RecordingStartReading.DiskThatWouldNotTakeIt(answer.Problem) is not { } because)
            {
                SetAsideWhenTheStartWasNotAnswered(due.Id, disk.Root, answer);

                return tried;
            }

            disks.Refused(due.Id, disk.Root, because);
            DiskRefused(due.Id, disk.Root, answer);

            tried = disk.Root.Equals(placement.Fixed) ? tried with { FixedRefused = because } : tried;
        }

        return tried;
    }

    private void SetAsideWhenTheStartWasNotAnswered(
        ReservationId reservation,
        OutputRoot disk,
        DriverCall<SessionSnapshot> answer)
    {
        if (answer.Outcome is not DriverCallOutcome.Unreachable)
        {
            return;
        }

        disks.Refused(reservation, disk, DiskPassedOver.StartUnanswered);

        logger.Log(
            told.IsNews(ADiskThatRefused, reservation.Value, $"{disk.Value}|{Why(answer)}")
                ? LogLevel.Warning
                : LogLevel.Debug,
            answer.Cause,
            "The driver did not answer the start of the recording of reservation {Reservation} on disk {Disk} "
            + "({Reason}) and holds no session for it; it may have begun writing there, so no other disk is tried "
            + "within this tick, and this disk goes last the next time.",
            reservation.Value,
            disk.Value,
            Why(answer));
    }

    private void DiskRefused(ReservationId reservation, OutputRoot disk, DriverCall<SessionSnapshot> answer)
        => logger.Log(
            told.IsNews(ADiskThatRefused, reservation.Value, $"{disk.Value}|{Why(answer)}")
                ? LogLevel.Warning
                : LogLevel.Debug,
            "Disk {Disk} would not take the recording of reservation {Reservation} ({Reason}); nothing was written "
            + "to it, the next disk in use is tried within this tick, and this disk goes last the next time.",
            disk.Value,
            reservation.Value,
            Why(answer));

    private async Task<ProgrammeSnapshot> SoundedAsync(RecordingTick due, CancellationToken cancellationToken)
        => await programmes.FindAsync(due.Programme.Id, cancellationToken) is { } announced
            ? due.Snapshot.HeardFrom(announced)
            : due.Snapshot;

    private async Task<(SessionStanding Standing, SessionSnapshot? Session)> StandingAsync(
        DriverCall<SessionSnapshot> answer,
        SessionId issued,
        CancellationToken cancellationToken)
    {
        if (answer.TryGetValue(out SessionSnapshot? session))
        {
            return (SessionStanding.Standing, session);
        }

        if (answer.Outcome is DriverCallOutcome.Refused)
        {
            return (SessionStanding.NothingStarted, null);
        }

        DriverCall<SessionSnapshot> asked = await driver.GetSessionAsync(issued, cancellationToken);

        if (asked.TryGetValue(out SessionSnapshot? held))
        {
            return (SessionStanding.Standing, held);
        }

        return asked.Outcome is DriverCallOutcome.Refused
            ? (SessionStanding.NothingStarted, null)
            : (SessionStanding.Unknowable, null);
    }

    private void StartFailed(ReservationId reservation, Exception failure)
        => logger.Log(
            told.IsNews(AStartThatFailed, reservation.Value, failure.GetType().FullName ?? string.Empty)
                ? LogLevel.Error
                : LogLevel.Debug,
            failure,
            "Starting reservation {Reservation} failed; what was begun for it is undone and the next tick tries "
            + "again.",
            reservation.Value);

    private void TickFailedFor(ReservationId reservation, Exception failure)
        => logger.Log(
            told.IsNews(ATickThatFailedForIt, reservation.Value, failure.GetType().FullName ?? string.Empty)
                ? LogLevel.Error
                : LogLevel.Debug,
            failure,
            "Reservation {Reservation} could not be taken through this tick; the other reservations of the tick go "
            + "on and the next tick comes back to it.",
            reservation.Value);

    private async Task<bool> AbandonAsync(ReservationId reservation, SessionId? issued, DateTime claimedAt)
    {
        try
        {
            if (issued is { } sessionId)
            {
                DriverCall<SessionSnapshot> stopped = await driver.StopSessionAsync(
                    sessionId,
                    StartAbandoned,
                    CancellationToken.None);

                if (stopped.Outcome is not DriverCallOutcome.Reached)
                {
                    logger.LogWarning(
                        stopped.Cause,
                        "Session {Session} begun for reservation {Reservation} could not be stopped after its start "
                        + "failed ({Outcome}: {Reason}); the claim on the reservation is kept so that nothing starts "
                        + "beside a session that may still stand.",
                        sessionId.Value,
                        reservation.Value,
                        stopped.Outcome,
                        Why(stopped));

                    return false;
                }
            }

            await reservations.ReleaseAsync(reservation, claimedAt, CancellationToken.None);

            return true;
        }
        catch (Exception failure) when (failure is DbException or DbUpdateException)
        {
            logger.LogError(
                failure,
                "Reservation {Reservation} could not be put back after its start failed; its claim or session "
                + "{Session} may still stand.",
                reservation.Value,
                issued?.Value);

            return false;
        }
    }

    private static RecordingRefusal Refusal(
        ReservationId reservation,
        DriverCall<SessionSnapshot>? answer,
        CandidateChannelId? tunedWith,
        IReadOnlyList<Recording> running)
    {
        if (answer is null)
        {
            return new RecordingRefusal(
                reservation,
                RecordingRefusalKind.NoDiskInUse,
                TuningRefusal.None,
                NoDiskWasInUse)
            {
                TunedWith = tunedWith,
            };
        }

        RecordingRefusalKind kind = answer.Outcome is DriverCallOutcome.Unreachable
            ? RecordingRefusalKind.DriverUnreachable
            : SessionRefusalReading.IsContended(answer.Problem)
                ? RecordingRefusalKind.TunerContended
                : RecordingRefusalKind.DriverRefused;

        return new RecordingRefusal(reservation, kind, TuningRefusal.None, Why(answer))
        {
            Reported = RecordingStartReading.Of(answer.Problem),
            Disk = RecordingStartReading.DiskThatWouldNotTakeIt(answer.Problem),
            TunedWith = tunedWith,
            RecordedInstead = RecordedInstead.AtTheRefusal(running),
            Cause = answer.Cause,
        };
    }

    private static bool NoDiskTookIt(Starting starting, int refusedBefore)
        => starting.Refused.Count > refusedBefore
            && starting.Refused[^1] is { Disk: not null } or { Kind: RecordingRefusalKind.NoDiskInUse };

    private static RetryAttempt WhatCameOf(Starting starting, int startedBefore, int refusedBefore)
    {
        RecordingRefusal? refused = starting.Refused.Count > refusedBefore ? starting.Refused[^1] : null;

        return RetryAttempt.Of(
            starting.Started.Count > startedBefore,
            refused?.Kind is RecordingRefusalKind.DriverRefused or RecordingRefusalKind.TunerContended,
            refused?.Reported);
    }

    private static RootDemand OnItsDisk(Recording recording)
        => new(
            recording.OutputRoot,
            RecordingDemand.AtTheHeaviestRate(recording.ExpectedWindowStart, recording.ExpectedWindowEnd));

    private static StartSessionRequest Request(RecordingId id, TuneParams tune, DateTime endsAt, OutputRoot disk)
        => new()
        {
            SessionId = RecordingSessions.Named(id),
            Purpose = SessionPurpose.Recording,
            Tuning = tune.ToLegacyRequest(),
            Tune = tune,
            OutputRoot = disk.Value,
            RecordingId = id.Wire,
            EndsAt = endsAt,
        };

    private sealed record StartTried(
        SessionStanding Standing,
        SessionSnapshot? Session,
        DriverCall<SessionSnapshot>? Answer,
        PlacedDisk? On,
        DiskPassedOver? FixedRefused)
    {
        public static StartTried Nowhere { get; } = new(SessionStanding.NothingStarted, null, null, null, null);
    }

    private sealed class Starting
    {
        public List<RecordingId> Started { get; } = [];

        public List<RecordingId> Unconfirmed { get; } = [];

        public List<RecordingRefusal> Refused { get; } = [];

        public List<ReservationId> Retried { get; } = [];

        public List<ReservationId> GaveUp { get; } = [];

        public List<ReservationId> HeldBack { get; } = [];
    }
}
