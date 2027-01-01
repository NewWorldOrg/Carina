using System.Data.Common;

using Carina.Domain.Channels;
using Carina.Domain.Programmes;
using Carina.Domain.Recordings;
using Carina.Domain.Reservations;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Carina.Infrastructure.Recordings;

public sealed class RecordingRetries(
    IReservationRepository reservations,
    IReservationOutcomeRepository outcomes,
    ICandidateChannelRepository candidates,
    IAnnouncedProgrammes programmes,
    IRecordingDiskRepository diskRows,
    DiskPrecheckService disks,
    RecordingSettings settings,
    RetryPolicy policy,
    ILogger<RecordingRetries> logger)
{
    public async Task<RetryHistory?> HistoryAsync(ReservationId reservation, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(reservation);

        return StartRetry.HistoryOf(await outcomes.ListForReservationAsync(reservation, cancellationToken));
    }

    public async Task<RetryVerdict> WeighAsync(
        RecordingTick due,
        RetryHistory history,
        TuningResolution resolution,
        IReadOnlyList<RootDemand> running,
        DateTime now,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(due);
        ArgumentNullException.ThrowIfNull(history);
        ArgumentNullException.ThrowIfNull(resolution);
        ArgumentNullException.ThrowIfNull(running);

        TuningParameters tuning = resolution.Tuning
            ?? throw new ArgumentException("A start is weighed for another attempt only on a channel it can tune.", nameof(resolution));
        CandidateChannel? candidate = resolution.CandidateChannelId is { } tunedWith
            ? await candidates.FindAsync(tunedWith, cancellationToken)
            : null;

        RetryVerdict verdict = StartRetry.For(
            new RetrySighting(
                history.FailureClasses,
                OrphanRecovery.StillOnAir(
                    await GuideSaysAsync(due, cancellationToken),
                    due.ProgrammeStillOn(now)),
                history.AttemptsSoFar,
                history.LastAttemptAt,
                candidate is { IsInRotation: false },
                candidate?.NextAttemptAt,
                await FoundNoRoomAsync(due, tuning, running, now, cancellationToken)),
            policy,
            now);

        if (verdict.Reason is { } reason)
        {
            await GiveUpAsync(
                due.Id,
                reason,
                reason is RetryGiveUp.NotTransient ? StartRetry.StructuralAmong(history.FailureClasses) : null,
                now,
                cancellationToken);
        }

        return verdict;
    }

    public async Task TriedAsync(
        ReservationId reservation,
        RetryAttempt attempt,
        DateTime at,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(reservation);
        ArgumentNullException.ThrowIfNull(attempt);

        if (await reservations.FindAsync(reservation, cancellationToken) is not { } found)
        {
            logger.LogWarning(
                "A start was tried again ({Result}) for reservation {Reservation}, which is gone, so the ledger has "
                + "nowhere to write it down.",
                attempt.Result,
                reservation.Value);

            return;
        }

        await outcomes.AddAsync(
            ReservationOutcome.RecordRetry(ReservationOutcomeId.New(), found, attempt, at),
            cancellationToken);
    }

    private async Task GiveUpAsync(
        ReservationId reservation,
        RetryGiveUp because,
        TuneFailureKind? structural,
        DateTime at,
        CancellationToken cancellationToken)
    {
        if (await reservations.FindAsync(reservation, cancellationToken) is not { } found)
        {
            logger.LogWarning(
                "Trying a start again was given up ({Reason}) for reservation {Reservation}, which is gone, so the "
                + "ledger has nowhere to write it down.",
                because,
                reservation.Value);

            return;
        }

        await outcomes.AddAsync(
            ReservationOutcome.RecordGivingUp(ReservationOutcomeId.New(), found, because, structural, at),
            cancellationToken);

        logger.LogWarning(
            "Reservation {Reservation}, whose start failed, is not started again: {Reason} ({Structural}).",
            reservation.Value,
            because,
            structural);
    }

    private async Task<GuideStanding> GuideSaysAsync(RecordingTick due, CancellationToken cancellationToken)
    {
        try
        {
            return GuideReading.Of(
                await programmes.FindAsync(due.Programme.Id, cancellationToken),
                await programmes.HeardWholeAtAsync(due.NetworkId.Value, due.ServiceId.Value, cancellationToken));
        }
        catch (Exception failure) when (failure is DbException or DbUpdateException)
        {
            logger.LogWarning(
                failure,
                "The guide could not be read while the failed start of reservation {Reservation} was weighed for "
                + "another attempt, so only the window the reservation promised says whether its programme is "
                + "still on the air.",
                due.Id.Value);

            return GuideStanding.NothingKnown;
        }
    }

    private async Task<bool> FoundNoRoomAsync(
        RecordingTick due,
        TuningParameters tuning,
        IReadOnlyList<RootDemand> running,
        DateTime now,
        CancellationToken cancellationToken)
    {
        RecordingWindow window = RecordingWindow.Promised(due.EffectiveStartAt, due.EffectiveEndAt, settings.TuningLead);

        RecordingPlacement placement = await disks.ForARetryAsync(
            await diskRows.ListAsync(cancellationToken),
            new RecordingDemand(tuning.Typed().Kind, window.Start, window.End),
            running,
            now,
            cancellationToken);

        return placement.EveryDiskIsMeasuredAndShort;
    }
}
