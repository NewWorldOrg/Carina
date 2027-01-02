using Carina.Domain.Channels;
using Carina.Domain.Driver;
using Carina.Domain.Programmes;
using Carina.Domain.Quality;
using Carina.Domain.Recordings;
using Carina.Infrastructure.Collection;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using Puppis.Contracts;

namespace Carina.Infrastructure.Recordings;

public sealed record OrphanRecovered(int Found, int Readopted, int Resumed, int Marked, int LeftOpen)
{
    public static readonly OrphanRecovered Nothing = new(0, 0, 0, 0, 0);

    public bool SaysAnything => Resumed > 0 || Marked > 0 || LeftOpen > 0;
}

public sealed class OrphanRecoveryService(
    IServiceScopeFactory scopes,
    IDriverClient driver,
    IRecordingFileWeigher weigher,
    TimeProvider clock,
    ILogger<OrphanRecoveryService> logger) : IDriverSessionResyncHook
{
    private string? takenUpUnder;

    public async Task ReadoptAsync(
        DriverHello hello,
        IReadOnlyList<SessionSnapshot> sessions,
        CancellationToken cancellationToken)
        => Report(await RecoverAsync(hello, sessions, cancellationToken));

    public async Task<OrphanRecovered> RecoverAsync(
        DriverHello hello,
        IReadOnlyList<SessionSnapshot> sessions,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(hello);
        ArgumentNullException.ThrowIfNull(sessions);

        bool another = takenUpUnder is { } before
                       && !string.Equals(before, hello.InstanceId, StringComparison.Ordinal);
        DateTime now = clock.GetUtcNow().UtcDateTime;
        IReadOnlyList<Recording> left = await InFlightAsync(cancellationToken);
        var tally = new Tally();

        foreach (Recording recording in left)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                await OneAsync(recording, hello, sessions, another, now, tally, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception failure)
            {
                logger.LogError(
                    failure,
                    "Recording {Recording} could not be taken back, which leaves it in flight for the next pass "
                    + "to try again and leaves its file where it is.",
                    recording.Id.Wire);
            }
        }

        takenUpUnder = hello.InstanceId;

        return tally.Read(left.Count);
    }

    private async Task OneAsync(
        Recording recording,
        DriverHello hello,
        IReadOnlyList<SessionSnapshot> sessions,
        bool another,
        DateTime now,
        Tally tally,
        CancellationToken cancellationToken)
    {
        SessionSnapshot? named = SessionOf(sessions, recording);
        RecordingSessionCount? last = RecordingSessionCount.Ending(hello, named);

        if (SessionRefusalReading.FilledTheDisk(named))
        {
            await FailOnAFullDiskAsync(recording, last, now, tally, cancellationToken);

            return;
        }

        SessionSnapshot? standing = StillWriting(named);
        var sighting = new OrphanSighting(
            another,
            standing is not null,
            OrphanRecovery.StillOnAir(
                await GuideSaysAsync(recording, cancellationToken),
                !recording.IsOver(now)),
            named is { StopReason: SessionStopReason.EndTimeReached });

        switch (OrphanRecovery.For(sighting))
        {
            case OrphanTreatment.ReadoptTheSession:
                await ReadoptOneAsync(recording, standing!, now, tally, cancellationToken);

                break;

            case OrphanTreatment.ResumeIntoTheSameFile:
                await ResumeAsync(recording, another, now, tally, cancellationToken);

                break;

            case OrphanTreatment.LeaveForTheWatch:
                LeaveForTheWatch(recording);

                break;

            default:
                await MarkAsync(recording, another, last, now, tally, cancellationToken);

                break;
        }
    }

    private async Task ReadoptOneAsync(
        Recording recording,
        SessionSnapshot standing,
        DateTime now,
        Tally tally,
        CancellationToken cancellationToken)
    {
        await ApplyAsync(
            recording.Id,
            loaded =>
            {
                bool named = loaded.TunerDeviceId is not null;

                loaded.Adopt(standing.DeviceId);

                return RecordingResumption.CloseAnyOpenBreak(loaded, now)
                       || (!named && loaded.TunerDeviceId is not null);
            },
            cancellationToken);

        tally.Readopted++;
    }

    private async Task ResumeAsync(
        Recording recording,
        bool another,
        DateTime now,
        Tally tally,
        CancellationToken cancellationToken)
    {
        RecordingFault fault = OrphanRecovery.WhyNothingWasWritingIt(another);
        DateTime? lastWritten = await weigher.LastWrittenAsync(
            recording.OutputRoot,
            recording.FileName,
            cancellationToken);

        bool openedHere = await ApplyAsync(
            recording.Id,
            loaded => RecordingResumption.OpenABreak(
                loaded,
                fault,
                loaded.StoppedWritingAt(lastWritten, now)),
            cancellationToken);

        if (await TuneOfAsync(recording, cancellationToken) is not { } tune)
        {
            tally.LeftOpen++;

            return;
        }

        DriverCall<SessionSnapshot> answer = await driver.StartSessionAsync(
            RecordingResumption.Request(recording, tune),
            cancellationToken);

        if (!answer.TryGetValue(out SessionSnapshot? reopened))
        {
            tally.LeftOpen++;
            WhyItWasNotOpened(recording, answer);

            return;
        }

        DateTime at = clock.GetUtcNow().UtcDateTime;
        Interruption? closed = null;

        bool kept = await ApplyAsync(
            recording.Id,
            loaded =>
            {
                loaded.Adopt(reopened.DeviceId);
                closed = RecordingResumption.CloseAnyOpenBreak(loaded, at) ? loaded.Interruptions[^1] : null;

                return true;
            },
            cancellationToken);

        tally.Resumed++;
        TellItCarriesOn(recording, kept ? closed : null, lastWritten is not null || !openedHere);
    }

    private void TellItCarriesOn(Recording recording, Interruption? closed, bool whenTheWritingStoppedIsKnown)
    {
        if (closed is not { ResumedAt: { } until })
        {
            logger.LogWarning(
                "Recording {Recording} was left running by a driver that is gone and carries on into the file it "
                + "already has; this pass did not close a break in it, so how long nothing was written to the "
                + "file is not said here.",
                recording.Id.Wire);

            return;
        }

        if (!whenTheWritingStoppedIsKnown)
        {
            logger.LogWarning(
                "Recording {Recording} was left running by a driver that is gone and carries on into the file it "
                + "already has from {Until:O}; when the file was last written could not be read, so how long "
                + "nothing was written to it is not known.",
                recording.Id.Wire,
                until);

            return;
        }

        logger.LogWarning(
            "Recording {Recording} was left running by a driver that is gone: nothing was written to its file "
            + "from {From:O} until {Until:O}, {Seconds:0} second(s), and it carries on into the file it already "
            + "has.",
            recording.Id.Wire,
            closed.OccurredAt,
            until,
            (until - closed.OccurredAt).TotalSeconds);
    }

    private void WhyItWasNotOpened(Recording recording, DriverCall<SessionSnapshot> answer)
    {
        if (answer.Problem?.Title is SessionRefusalTitles.DuplicateSession
            or SessionRefusalTitles.RecordingAlreadyExists)
        {
            logger.LogInformation(
                "Recording {Recording} is still on the air and the driver already holds a stream of its own name "
                + "({Problem}), so a second one was not opened for it; what is running keeps the file and the "
                + "break is closed by the pass that watches it.",
                recording.Id.Wire,
                answer.Problem?.Title);

            return;
        }

        logger.LogWarning(
            answer.Cause,
            "Recording {Recording} is still on the air and the driver would not take it up again "
            + "({Outcome}: {Reason}); it stays interrupted and its file is untouched.",
            recording.Id.Wire,
            answer.Outcome,
            answer.Problem?.Title ?? answer.Failure ?? "the driver described no session");
    }

    private void LeaveForTheWatch(Recording recording)
        => logger.LogInformation(
            "Recording {Recording} was stopped by the driver at the end it was opened with, so it is left for "
            + "the pass that watches the stream to judge rather than marked for what was left of it.",
            recording.Id.Wire);

    private void LeaveUnweighed(Recording recording)
        => logger.LogWarning(
            "The file of recording {Recording} under output root {Root} did not say how large it is in time, so "
            + "the recording is not concluded here and is left for the pass that watches the stream.",
            recording.Id.Wire,
            recording.OutputRoot.Value);

    private async Task MarkAsync(
        Recording recording,
        bool another,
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
        QualityBands bands = await BandsAsync(now, cancellationToken);
        RecordingOutcome outcome = OrphanRecovery.WhatIsLeftOf(weighed);

        bool marked = await ApplyAsync(
            recording.Id,
            loaded =>
            {
                last?.LastInto(loaded, now);
                loaded.SettleOnWhatWasLeft(another, weighed, bands, now);

                return true;
            },
            cancellationToken);

        if (!marked)
        {
            return;
        }

        tally.Marked++;

        logger.Log(
            outcome is RecordingOutcome.Failed ? LogLevel.Error : LogLevel.Warning,
            "Recording {Recording} was over and nothing was writing it, so it ends {Outcome} against a file of "
            + "{Bytes} byte(s) that stays where it is.",
            recording.Id.Wire,
            outcome,
            weighed);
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
            cancellationToken);

        if (!failed)
        {
            return;
        }

        tally.Marked++;

        logger.LogError(
            "Recording {Recording} was left by a stream the driver ended for want of room on the disk, so it "
            + "fails here rather than being opened again onto a disk with no room; its file of {Bytes} byte(s) "
            + "stays where it is.",
            recording.Id.Wire,
            weighed);
    }

    private void Report(OrphanRecovered recovered)
    {
        if (!recovered.SaysAnything)
        {
            return;
        }

        logger.LogInformation(
            "Of {Found} recording(s) the ledger still called running, {Readopted} were still being written, "
            + "{Resumed} carried on into the file they already had, {Marked} were marked for what was left of "
            + "them, and {LeftOpen} could not be taken up and stay interrupted.",
            recovered.Found,
            recovered.Readopted,
            recovered.Resumed,
            recovered.Marked,
            recovered.LeftOpen);
    }

    private static SessionSnapshot? SessionOf(IReadOnlyList<SessionSnapshot> sessions, Recording recording)
    {
        SessionId named = RecordingSessions.Named(recording.Id);

        foreach (SessionSnapshot session in sessions)
        {
            if (session.SessionId.Equals(named))
            {
                return session;
            }
        }

        return null;
    }

    private static SessionSnapshot? StillWriting(SessionSnapshot? session)
        => session is
        {
            Concluded: false,
            State: SessionState.Requested or SessionState.Active or SessionState.Stopping,
        }
            ? session
            : null;

    private async Task<QualityBands> BandsAsync(DateTime now, CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = scopes.CreateAsyncScope();

        return await scope.ServiceProvider
            .GetRequiredService<RecordingSettlementDomainService>()
            .BandsAsync(now, cancellationToken);
    }

    private async Task<GuideStanding> GuideSaysAsync(Recording recording, CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = scopes.CreateAsyncScope();
        IAnnouncedProgrammes programmes = scope.ServiceProvider.GetRequiredService<IAnnouncedProgrammes>();
        DateTime? heardWholeAt = await programmes.HeardWholeAtAsync(
            recording.NetworkId.Value,
            recording.ServiceId.Value,
            cancellationToken);

        return GuideReading.Of(
            await programmes.FindAsync(recording.Programme.Id, cancellationToken),
            heardWholeAt);
    }

    private async Task<IReadOnlyList<Recording>> InFlightAsync(CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = scopes.CreateAsyncScope();

        return await scope.ServiceProvider
            .GetRequiredService<IRecordingRepository>()
            .ListInFlightAsync(cancellationToken);
    }

    private async Task<TuneParams?> TuneOfAsync(Recording recording, CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = scopes.CreateAsyncScope();
        TuningResolution resolution = await scope.ServiceProvider
            .GetRequiredService<IServiceTuningDirectory>()
            .ResolveTuningAsync(recording.NetworkId, recording.ServiceId, cancellationToken);

        if (resolution.Tuning is not { } tuning)
        {
            logger.LogWarning(
                "Recording {Recording} is on a service this catalogue can no longer tune ({Refusal}), so there is "
                + "no stream to put it back on.",
                recording.Id.Wire,
                resolution.Refusal);

            return null;
        }

        return tuning.Typed();
    }

    private async Task<bool> ApplyAsync(
        RecordingId id,
        Func<Recording, bool> change,
        CancellationToken cancellationToken)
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
        catch (DbUpdateConcurrencyException collision)
        {
            logger.LogInformation(
                collision,
                "Recording {Recording} was written by something else while it was being taken back; what that "
                + "wrote stands and the next pass reads the row again.",
                id.Wire);

            return false;
        }
    }

    private sealed class Tally
    {
        public int Readopted { get; set; }

        public int Resumed { get; set; }

        public int Marked { get; set; }

        public int LeftOpen { get; set; }

        public OrphanRecovered Read(int found)
            => new(found, Readopted, Resumed, Marked, LeftOpen);
    }
}
