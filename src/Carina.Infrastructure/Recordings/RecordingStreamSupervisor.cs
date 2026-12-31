using Carina.Domain.Channels;
using Carina.Domain.Driver;
using Carina.Domain.DriverStatus;
using Carina.Domain.Quality;
using Carina.Domain.Recordings;
using Carina.Infrastructure.Collection;
using Carina.Infrastructure.Logs;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using Puppis.Contracts;

namespace Carina.Infrastructure.Recordings;

public sealed record RecordingWatch(
    int Watched,
    int Kept,
    int Broken,
    int Resumed,
    int Settled,
    int Collisions,
    int LeftOpen,
    int StoodDown,
    int OutOfTouch,
    int Advanced)
{
    public static readonly RecordingWatch Nothing = new(0, 0, 0, 0, 0, 0, 0, 0, 0, 0);

    public bool SaysAnything
        => Broken > 0 || Resumed > 0 || Settled > 0 || Collisions > 0 || LeftOpen > 0 || StoodDown > 0
           || OutOfTouch > 0;

    public bool AnythingMoved => Broken > 0 || Resumed > 0 || Settled > 0;

    public bool CountsMoved => Advanced > 0;
}

public sealed class RecordingStreamSupervisor(
    IServiceScopeFactory scopes,
    IDriverClient driver,
    IDriverStatusReader status,
    IRecordingFileWeigher weigher,
    RecordingWatchSettings settings,
    TimeProvider clock,
    ILogger<RecordingStreamSupervisor> logger)
{
    public const string AlreadyEnded = "this recording already ended on the other side";

    private const string NoSuchSession = "noSuchSession";

    private const string NothingNoted = "nothing";

    private const string OutOfTouchWith = "a driver that would not say what it holds";

    private const string LeftWithoutAStream = "a stream that could not be opened again";

    private const string NotTunable = "a service that can no longer be tuned";

    private const string NotJudgedYet = "an end that could not be judged yet";

    private const string NotWeighedYet = "a file that did not say how large it is";

    private const string NotStoodDown = "a session that could not be asked to stop";

    private static readonly string[] Troubles =
        [OutOfTouchWith, LeftWithoutAStream, NotTunable, NotJudgedYet, NotWeighedYet, NotStoodDown];

    private readonly TroublesAlreadyTold told = new();

    private enum Standing
    {
        Running = 1,

        Ended = 2,

        Unknowable = 3,
    }

    public async Task<RecordingWatch> WatchAsync(CancellationToken cancellationToken)
    {
        DateTime now = clock.GetUtcNow().UtcDateTime;
        DriverObservation observation = await status.ReadAsync(cancellationToken);
        IReadOnlyList<Recording> running = await InFlightAsync(cancellationToken);
        var tally = new Tally();

        ForgetAllBut(running);

        foreach (Recording recording in running)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                await WatchOneAsync(recording, observation.Hello, now, tally, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception failure)
            {
                logger.LogError(
                    failure,
                    "Watching recording {Recording} failed, which leaves it running and untouched.",
                    recording.Id.Wire);
            }
        }

        return tally.Read(running.Count);
    }

    private void ForgetAllBut(IReadOnlyList<Recording> running)
    {
        HashSet<Guid> watched = running.Select(recording => recording.Id.Value).ToHashSet();

        foreach (string trouble in Troubles)
        {
            told.KeepOnly(trouble, watched);
        }
    }

    private async Task<IReadOnlyList<Recording>> InFlightAsync(CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = scopes.CreateAsyncScope();

        return await scope.ServiceProvider
            .GetRequiredService<IRecordingRepository>()
            .ListInFlightAsync(cancellationToken);
    }

    private async Task WatchOneAsync(
        Recording recording,
        DriverHello? hello,
        DateTime now,
        Tally tally,
        CancellationToken cancellationToken)
    {
        DriverCall<SessionSnapshot> asked = await driver.GetSessionAsync(
            RecordingSessions.Named(recording.Id),
            cancellationToken);
        (Standing standing, SessionSnapshot? session) = StandingOf(asked);

        if (standing is Standing.Unknowable)
        {
            OutOfTouch(recording, asked, now, tally);

            return;
        }

        if (told.Cleared(OutOfTouchWith, recording.Id.Value))
        {
            logger.LogInformation(
                "The driver says what it holds for recording {Recording} again.",
                recording.Id.Wire);
        }

        if (await FreshAsync(recording.Id, cancellationToken) is not { } row)
        {
            return;
        }

        if (standing is Standing.Running && session is { } live)
        {
            if (row.IsOver(now))
            {
                await StandDownAsync(row, live, tally, cancellationToken);
            }
            else
            {
                await KeepUpAsync(row, live, hello, now, tally, cancellationToken);
            }

            return;
        }

        RecordingSessionCount? last = RecordingSessionCount.Ending(hello, session);

        if (SessionRefusalReading.FilledTheDisk(session))
        {
            await FailOnAFullDiskAsync(row, last, now, tally, cancellationToken);

            return;
        }

        if (row.IsOver(now))
        {
            if (session is null)
            {
                await MarkWhatWasLeftBehindAsync(row, now, tally, cancellationToken);
            }
            else
            {
                await SettleAsync(row, session, last, now, tally, cancellationToken);
            }

            return;
        }

        await ReopenAsync(row, session, now, tally, cancellationToken);
    }

    private async Task FailOnAFullDiskAsync(
        Recording recording,
        RecordingSessionCount? last,
        DateTime now,
        Tally tally,
        CancellationToken cancellationToken)
    {
        FileWeighing weighing = await weigher.WeighAsync(recording.OutputRoot, recording.FileName, cancellationToken);

        if (weighing.IsUnanswered)
        {
            LeaveUnweighed(recording);

            return;
        }

        long? weighed = weighing.Bytes;

        bool failed = await ApplyAsync(
            recording.Id,
            loaded =>
            {
                last?.LastInto(loaded, now);
                loaded.FailOnAFullDisk(weighed, now);

                return true;
            },
            tally,
            cancellationToken);

        if (!failed)
        {
            return;
        }

        tally.Settled++;

        logger.LogError(
            "Recording {Recording} stopped because the disk it is written to is full, so it fails here rather than "
            + "being opened again onto a disk with no room; its file of {Bytes} byte(s) stays where it is.",
            recording.Id.Wire,
            weighed);
    }

    private async Task<Recording?> FreshAsync(RecordingId id, CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = scopes.CreateAsyncScope();
        Recording? read = await scope.ServiceProvider
            .GetRequiredService<IRecordingRepository>()
            .FindAsync(id, cancellationToken);

        return read is { IsInFlight: true } ? read : null;
    }

    private void OutOfTouch(Recording recording, DriverCall<SessionSnapshot> asked, DateTime now, Tally tally)
    {
        tally.OutOfTouch++;

        bool over = recording.IsOver(now);
        string reason = asked.Problem?.Title ?? asked.Failure ?? $"a session in state {asked.Value?.State}";
        LogLevel level = told.IsNews(OutOfTouchWith, recording.Id.Value, $"{asked.Outcome}|{reason}|{over}")
            ? LogLevel.Warning
            : LogLevel.Debug;

        if (over)
        {
            logger.Log(
                level,
                asked.Cause,
                "Recording {Recording} is over and the driver will not say whether anything is still writing it "
                + "({Outcome}: {Reason}), so it stays in flight for recovery rather than being given an outcome "
                + "nothing observed.",
                recording.Id.Wire,
                asked.Outcome,
                reason);

            return;
        }

        logger.Log(
            level,
            asked.Cause,
            "The driver would not say what it holds for recording {Recording} ({Outcome}: {Reason}), which says "
            + "nothing about whether the recording is still being written, so nothing is decided from it and the "
            + "next watch asks again.",
            recording.Id.Wire,
            asked.Outcome,
            reason);
    }

    private async Task StandDownAsync(
        Recording recording,
        SessionSnapshot session,
        Tally tally,
        CancellationToken cancellationToken)
    {
        if (session.State is SessionState.Stopping)
        {
            return;
        }

        tally.StoodDown++;

        logger.LogWarning(
            "Recording {Recording} has already ended on this side and the driver is still writing it, so the "
            + "session is asked to stop rather than being counted into a recording that is over.",
            recording.Id.Wire);

        DriverCall<SessionSnapshot> stopped = await driver.StopSessionAsync(
            RecordingSessions.Named(recording.Id),
            AlreadyEnded,
            cancellationToken);

        if (stopped.Outcome is DriverCallOutcome.Reached)
        {
            told.Cleared(NotStoodDown, recording.Id.Value);

            return;
        }

        string reason = stopped.Problem?.Title ?? stopped.Failure ?? "the driver answered without saying why";

        logger.Log(
            told.IsNews(NotStoodDown, recording.Id.Value, $"{stopped.Outcome}|{reason}") ? LogLevel.Warning : LogLevel.Debug,
            stopped.Cause,
            "The session still writing recording {Recording}, which has ended on this side, could not be asked to "
            + "stop ({Outcome}: {Reason}); the next watch asks again.",
            recording.Id.Wire,
            stopped.Outcome,
            reason);
    }

    private static (Standing Standing, SessionSnapshot? Session) StandingOf(DriverCall<SessionSnapshot> asked)
    {
        if (asked.Outcome is DriverCallOutcome.Refused)
        {
            return string.Equals(asked.Problem?.Title, NoSuchSession, StringComparison.Ordinal)
                ? (Standing.Ended, null)
                : (Standing.Unknowable, null);
        }

        if (!asked.TryGetValue(out SessionSnapshot? session))
        {
            return (Standing.Unknowable, null);
        }

        if (session.Concluded || session.State is SessionState.Stopped or SessionState.Failed)
        {
            return (Standing.Ended, session);
        }

        return session.State is SessionState.Requested or SessionState.Active or SessionState.Stopping
            ? (Standing.Running, session)
            : (Standing.Unknowable, session);
    }

    private async Task KeepUpAsync(
        Recording recording,
        SessionSnapshot session,
        DriverHello? hello,
        DateTime now,
        Tally tally,
        CancellationToken cancellationToken)
    {
        if (hello is null)
        {
            return;
        }

        RecordingSessionCount count = RecordingSessionCount.Of(hello, session);
        DateTime opened = count.Opened;
        RecordingGap? gap = GapBefore(session);
        bool resumed = false;
        bool advanced = false;

        bool kept = await ApplyAsync(
            recording.Id,
            loaded =>
            {
                if (!loaded.KeepsCountingAt(now))
                {
                    return false;
                }

                loaded.Adopt(session.DeviceId);
                DropCounters countedBefore = loaded.Counters;
                DropTimeline placedBefore = loaded.Positions;
                long? scrambledBefore = loaded.ScrambledPackets;
                long overflowsBefore = loaded.EovfCount;
                bool wrote = Advance(loaded, opened, now);
                bool missed = gap is not null && loaded.Follows(gap);

                if (missed)
                {
                    loaded.Missed(gap!);
                }

                count.Into(loaded, now);
                bool measured = ReadsDifferently(loaded, countedBefore, placedBefore, scrambledBefore, overflowsBefore);
                advanced = wrote || measured || missed;
                resumed = RecordingResumption.CloseAnyOpenBreak(loaded, missed ? gap!.Until : now);

                return true;
            },
            tally,
            cancellationToken);

        if (!kept)
        {
            return;
        }

        tally.Kept++;

        if (advanced)
        {
            tally.Advanced++;
        }

        if (resumed)
        {
            tally.Resumed++;

            WrittenAgain(recording);
        }
    }

    private void WrittenAgain(Recording recording)
    {
        told.Cleared(LeftWithoutAStream, recording.Id.Value);
        told.Cleared(NotTunable, recording.Id.Value);

        logger.LogInformation("Recording {Recording} is being written again.", recording.Id.Wire);
    }

    private async Task ReopenAsync(
        Recording recording,
        SessionSnapshot? session,
        DateTime now,
        Tally tally,
        CancellationToken cancellationToken)
    {
        RecordingFault fault = BrokeItOff(session);
        TuneFailureKind? tuneFailure = SessionRefusalReading.TuneFailureIn(session);
        DateTime? lastWritten = await weigher.LastWrittenAsync(
            recording.OutputRoot,
            recording.FileName,
            cancellationToken);
        bool over = false;

        bool broke = await ApplyAsync(
            recording.Id,
            loaded =>
            {
                over = loaded.IsOver(now);

                if (over
                    || !RecordingResumption.OpenABreak(
                        loaded,
                        fault,
                        loaded.StoppedWritingAt(lastWritten, now)))
                {
                    return false;
                }

                if (tuneFailure is not null && session is not null)
                {
                    loaded.Adopt(session.DeviceId);
                    loaded.Note(new OutcomeDetail(fault, tuneFailure, string.Empty, now));
                }

                return true;
            },
            tally,
            cancellationToken);

        if (over)
        {
            return;
        }

        if (broke)
        {
            tally.Broken++;

            logger.LogWarning(
                "Recording {Recording} lost its stream ({Fault}); it is being opened again.",
                recording.Id.Wire,
                fault);
        }

        if (await TuneOfAsync(recording, cancellationToken) is not { } tune)
        {
            tally.LeftOpen++;

            return;
        }

        DriverCall<SessionSnapshot>? refused = null;

        for (int attempt = 1; attempt <= settings.AttemptsAtReopening; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            DriverCall<SessionSnapshot> answer = await driver.StartSessionAsync(
                RecordingResumption.Request(recording, tune),
                cancellationToken);

            if (answer.TryGetValue(out SessionSnapshot? reopened))
            {
                await ResumedAsync(recording, reopened, tally, cancellationToken);

                return;
            }

            refused = answer;

            if (attempt < settings.AttemptsAtReopening)
            {
                await Task.Delay(settings.BetweenReopenings, clock, cancellationToken);
            }
        }

        tally.LeftOpen++;

        string? problem = refused?.Problem?.Title ?? refused?.Failure;

        logger.Log(
            told.IsNews(LeftWithoutAStream, recording.Id.Value, $"{refused?.Outcome}|{problem}")
                ? LogLevel.Warning
                : LogLevel.Debug,
            refused?.Cause,
            "Recording {Recording} has lost its stream and {Attempts} attempts to open it again were refused "
            + "({Outcome}: {Problem}); the recording stays interrupted and the next watch tries again.",
            recording.Id.Wire,
            settings.AttemptsAtReopening,
            refused?.Outcome,
            problem);
    }

    private async Task ResumedAsync(
        Recording recording,
        SessionSnapshot reopened,
        Tally tally,
        CancellationToken cancellationToken)
    {
        DateTime at = clock.GetUtcNow().UtcDateTime;
        bool resumed = false;

        bool saved = await ApplyAsync(
            recording.Id,
            loaded =>
            {
                loaded.Adopt(reopened.DeviceId);
                resumed = RecordingResumption.CloseAnyOpenBreak(loaded, at);

                return true;
            },
            tally,
            cancellationToken);

        if (saved && resumed)
        {
            tally.Resumed++;

            WrittenAgain(recording);
        }
    }

    private void LeaveUnweighed(Recording recording)
        => logger.Log(
            told.IsNews(NotWeighedYet, recording.Id.Value, recording.OutputRoot.Value) ? LogLevel.Warning : LogLevel.Debug,
            "The file of recording {Recording} under output root {Root} did not say how large it is in time, so "
            + "the recording is not concluded on this pass and is weighed again on the next.",
            recording.Id.Wire,
            recording.OutputRoot.Value);

    private async Task MarkWhatWasLeftBehindAsync(
        Recording recording,
        DateTime now,
        Tally tally,
        CancellationToken cancellationToken)
    {
        FileWeighing weighing = await weigher.WeighAsync(recording.OutputRoot, recording.FileName, cancellationToken);

        if (weighing.IsUnanswered)
        {
            LeaveUnweighed(recording);

            return;
        }

        long? weighed = weighing.Bytes;
        QualityBands bands = await BandsAsync(now, cancellationToken);
        RecordingOutcome outcome = OrphanRecovery.WhatIsLeftOf(weighed);

        bool marked = await ApplyAsync(
            recording.Id,
            loaded =>
            {
                if (!loaded.IsOver(now))
                {
                    return false;
                }

                loaded.SettleOnWhatWasLeft(false, weighed, bands, now);

                return true;
            },
            tally,
            cancellationToken);

        if (!marked)
        {
            return;
        }

        tally.Settled++;

        logger.Log(
            outcome is RecordingOutcome.Failed ? LogLevel.Error : LogLevel.Warning,
            "Recording {Recording} is over and the driver knows no session of its name, so nothing concluded it; "
            + "it ends {Outcome} against a file of {Bytes} byte(s) that stays where it is.",
            recording.Id.Wire,
            outcome,
            weighed);
    }

    private async Task SettleAsync(
        Recording recording,
        SessionSnapshot session,
        RecordingSessionCount? last,
        DateTime now,
        Tally tally,
        CancellationToken cancellationToken)
    {
        if (await RateOfAsync(recording, cancellationToken) is not { } bitrate)
        {
            return;
        }

        FileWeighing weighing = await weigher.WeighAsync(recording.OutputRoot, recording.FileName, cancellationToken);

        if (weighing.IsUnanswered)
        {
            LeaveUnweighed(recording);

            return;
        }

        long? weighed = weighing.Bytes;
        DateTime? lastWritten = await weigher.LastWrittenAsync(
            recording.OutputRoot,
            recording.FileName,
            cancellationToken);
        QualityBands bands = await BandsAsync(now, cancellationToken);
        RecordingOutcome outcome = RecordingOutcome.Failed;
        string faults = string.Empty;
        string breaks = string.Empty;
        int gaps = 0;
        double missedSeconds = 0;
        bool cutShortOnlyByHand = false;

        bool settled = await ApplyAsync(
            recording.Id,
            loaded =>
            {
                if (!loaded.IsOver(now))
                {
                    return false;
                }

                if (session.StopReason is SessionStopReason.EndTimeReached)
                {
                    loaded.ReachedItsEnd(session.EndsAt?.UtcDateTime, now);
                }

                if (session.StopReason is SessionStopReason.EndTimeReached or SessionStopReason.Requested)
                {
                    loaded.WroteUntilItsEnd(session.StartedAt.UtcDateTime, session.EndsAt?.UtcDateTime);
                }

                loaded.WroteUntilStoppedByHand(session.StartedAt.UtcDateTime, lastWritten);
                last?.LastInto(loaded, now);
                loaded.Conclude(weighed, bitrate, bands, now);
                outcome = loaded.Outcome ?? outcome;
                faults = string.Join(", ", loaded.OutcomeDetail.Select(detail => detail.Fault).Distinct());
                breaks = string.Join(", ", loaded.Interruptions.Select(interruption => interruption.Fault).Distinct());
                gaps = loaded.Gaps.Count;
                missedSeconds = Math.Round(TimeSpan.FromMilliseconds(loaded.MissedMs).TotalSeconds, 1);
                cutShortOnlyByHand = RecordingFaults.CutShortOnlyByHand(
                    loaded.Outcome,
                    [.. loaded.OutcomeDetail.Select(detail => detail.Fault)]);

                return true;
            },
            tally,
            cancellationToken);

        if (!settled)
        {
            return;
        }

        tally.Settled++;

        logger.Log(
            outcome switch
            {
                RecordingOutcome.Failed => LogLevel.Error,
                RecordingOutcome.Truncated when !cutShortOnlyByHand => LogLevel.Warning,
                _ => LogLevel.Information,
            },
            "Recording {Recording} ended {Outcome} against a file of {Bytes} byte(s) with {Gaps} gap(s) of {MissedSeconds} second(s) in all; broken off by: {Breaks}; noted against it: {Faults}.",
            recording.Id.Wire,
            outcome,
            weighed,
            gaps,
            missedSeconds,
            breaks.Length > 0 ? breaks : NothingNoted,
            faults.Length > 0 ? faults : NothingNoted);
    }

    private async Task<QualityBands> BandsAsync(DateTime now, CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = scopes.CreateAsyncScope();

        return await scope.ServiceProvider
            .GetRequiredService<RecordingSettlementDomainService>()
            .BandsAsync(now, cancellationToken);
    }

    private async Task<TuneParams?> TuneOfAsync(Recording recording, CancellationToken cancellationToken)
    {
        TuningResolution resolution = await ResolveAsync(recording, cancellationToken);

        if (resolution.Tuning is not { } tuning)
        {
            logger.Log(
                told.IsNews(NotTunable, recording.Id.Value, resolution.Refusal.ToString())
                    ? LogLevel.Warning
                    : LogLevel.Debug,
                "Recording {Recording} is on a service this catalogue can no longer tune ({Refusal}), so there is "
                + "no stream to put it back on.",
                recording.Id.Wire,
                resolution.Refusal);

            return null;
        }

        return tuning.Typed();
    }

    private async Task<ExpectedBitrate?> RateOfAsync(Recording recording, CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = scopes.CreateAsyncScope();
        SettlementRate rate = await scope.ServiceProvider
            .GetRequiredService<RecordingSettlementDomainService>()
            .RateAsync(recording, cancellationToken);

        if (rate.Bitrate is null)
        {
            logger.Log(
                told.IsNews(NotJudgedYet, recording.Id.Value, rate.Refusal.ToString())
                    ? LogLevel.Warning
                    : LogLevel.Debug,
                "Recording {Recording} is over and the catalogue named no channel for its service ({Refusal}), "
                + "so it is judged on a later pass.",
                recording.Id.Wire,
                rate.Refusal);
        }
        else if (rate.OfEveryKind)
        {
            logger.LogWarning(
                "Recording {Recording} is on a service this catalogue can no longer tune ({Refusal}), so its weight is "
                + "judged against the range every kind of broadcast falls in.",
                recording.Id.Wire,
                rate.Refusal);
        }

        return rate.Bitrate;
    }

    private async Task<TuningResolution> ResolveAsync(Recording recording, CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = scopes.CreateAsyncScope();

        return await scope.ServiceProvider
            .GetRequiredService<IServiceTuningDirectory>()
            .ResolveTuningAsync(recording.NetworkId, recording.ServiceId, cancellationToken);
    }

    private async Task<bool> ApplyAsync(
        RecordingId id,
        Func<Recording, bool> change,
        Tally tally,
        CancellationToken cancellationToken)
    {
        for (int attempt = 1; ; attempt++)
        {
            await using AsyncServiceScope scope = scopes.CreateAsyncScope();
            IRecordingRepository recordings = scope.ServiceProvider.GetRequiredService<IRecordingRepository>();
            Recording? loaded = await recordings.FindAsync(id, cancellationToken);

            if (loaded is null || !loaded.IsInFlight || !change(loaded))
            {
                return false;
            }

            try
            {
                await recordings.SaveAsync(loaded, cancellationToken);

                return true;
            }
            catch (DbUpdateConcurrencyException)
            {
                tally.Collisions++;

                if (attempt >= settings.AttemptsAtACollision)
                {
                    throw;
                }

                logger.LogInformation(
                    "Recording {Recording} was written by something else while this side was writing to it; "
                    + "the row is read again and this change is put on top of what landed.",
                    id.Wire);
            }
        }
    }

    private static RecordingFault BrokeItOff(SessionSnapshot? session)
        => session?.StopReason switch
        {
            SessionStopReason.Preempted => RecordingFault.TunerContended,
            SessionStopReason.DrainCapReached => RecordingFault.DrainGraceExpired,
            SessionStopReason.RecordingFailed => RecordingFault.StorageUnavailable,
            _ => SessionRefusalReading.TuneFailureIn(session) is null
                ? RecordingFault.DriverLost
                : RecordingFault.TuneFailed,
        };

    private static RecordingGap? GapBefore(SessionSnapshot session)
        => session.AppendedAfter is { } after
           && session.FirstWrittenAt is { } first
           && first > after
            ? new RecordingGap(after.UtcDateTime, first.UtcDateTime)
            : null;

    private static bool Advance(Recording recording, DateTime opened, DateTime now)
    {
        DateTime counted = recording.CountedUntil;
        DateTime from = opened > counted ? opened : counted;

        if (now <= from)
        {
            return false;
        }

        recording.Wrote(now - from);

        return true;
    }

    private static bool ReadsDifferently(
        Recording recording,
        DropCounters counters,
        DropTimeline positions,
        long? scrambled,
        long overflows)
        => !recording.Counters.Equals(counters)
           || recording.ScrambledPackets != scrambled
           || recording.EovfCount != overflows
           || recording.Positions.AnchorPcr != positions.AnchorPcr
           || !recording.Positions.Buckets.SequenceEqual(positions.Buckets)
           || !recording.Positions.Reanchors.SequenceEqual(positions.Reanchors);

    private sealed class Tally
    {
        public int Kept { get; set; }

        public int Broken { get; set; }

        public int Resumed { get; set; }

        public int Settled { get; set; }

        public int Collisions { get; set; }

        public int LeftOpen { get; set; }

        public int StoodDown { get; set; }

        public int OutOfTouch { get; set; }

        public int Advanced { get; set; }

        public RecordingWatch Read(int watched)
            => new(watched, Kept, Broken, Resumed, Settled, Collisions, LeftOpen, StoodDown, OutOfTouch, Advanced);
    }
}
