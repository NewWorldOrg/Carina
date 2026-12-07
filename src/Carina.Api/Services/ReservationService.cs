using Carina.Api.Common;
using Carina.Domain.Base;
using Carina.Domain.Events;
using Carina.Domain.Programmes;
using Carina.Domain.Reservations;
using Carina.Infrastructure.Reservations;

using Microsoft.EntityFrameworkCore;

using Puppis.Contracts;

namespace Carina.Api.Services;

public enum ReservationFailure
{
    NoSuchReservation = 1,

    NoSuchProgramme = 2,

    ProgrammeIsAShadow = 3,

    AlreadyReserved = 4,

    AlreadyRecording = 5,

    NotStanding = 6,

    NotCancelled = 7,

    AlreadyOver = 8,

    TunersCannotBeCounted = 9,

    SomethingArrivedWhileReading = 10,

    TurningIntoARecording = 11,

    RecordingCameOfIt = 12,

    StillToBeRecorded = 13,

    ProgrammeIsAMovedDuplicate = 14,
}

public sealed record ReservationSettlement(
    Reservation Reservation,
    AllocationVerdict? Verdict,
    IReadOnlyList<Reservation> Instead,
    IReadOnlyList<Reservation> Displaced,
    int SeatsLeftOut);

public sealed record ReservationDiscarded(ReservationId Id);

public sealed record ReservationDraft(
    ProgrammeId Programme,
    DateTime ProgrammeStartsAt,
    Priority Priority,
    Margin MarginBefore,
    Margin MarginAfter,
    bool EncodeWhenRecorded);

public sealed class ReservationService(
    IReservationRepository reservations,
    IReservationOutcomeRepository outcomes,
    ReservationPlanningDomainService planning,
    ReservationSchedulingService scheduler,
    IAppEventPublisher events,
    TimeProvider clock,
    ILogger<ReservationService> logger)
{
    public async Task<ServiceResult<PaginatedList<Reservation>>> ListAsync(
        ReservationQuery query,
        CancellationToken cancellationToken)
        => ServiceResult<PaginatedList<Reservation>>.Success(
            await reservations.ListAsync(query, cancellationToken));

    public async Task<ServiceResult<PaginatedList<ReservationOutcome>>> ListOutcomesAsync(
        ReservationOutcomeQuery query,
        CancellationToken cancellationToken)
        => ServiceResult<PaginatedList<ReservationOutcome>>.Success(
            await outcomes.ListAsync(query, cancellationToken));

    public async Task<ServiceResult<ReservationHealth>> HealthAsync(CancellationToken cancellationToken)
        => ServiceResult<ReservationHealth>.Success(
            await reservations.HealthAsync(clock.GetUtcNow().UtcDateTime, cancellationToken));

    public async Task<ServiceResult<Reservation, ReservationFailure>> FindAsync(
        ReservationId id,
        CancellationToken cancellationToken)
        => await reservations.FindAsync(id, cancellationToken) is { } reservation
            ? ServiceResult<Reservation, ReservationFailure>.Success(reservation)
            : Missing<Reservation>(id);

    public async Task<ServiceResult<ReservationSettlement, ReservationFailure>> CreateAsync(
        ReservationDraft draft,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(draft);

        ReservationPlanningConsidered considered =
            await planning.ConsiderAsync(draft.Programme, draft.ProgrammeStartsAt, cancellationToken);

        if (considered.Refusal is { } refusal)
        {
            return Refused(draft, refusal, considered);
        }

        Programme programme = considered.Programme!;
        BroadcastResolution resolution = considered.Resolution!;
        DateTime at = considered.At;
        var reference = new ProgrammeRef(
            programme.NetworkId,
            programme.ServiceId,
            programme.EventId,
            programme.StartsAt);
        BroadcastTarget? own = resolution.Targets.FirstOrDefault(target => target.Programme.Id.Equals(programme.Id));
        Reservation planned = Planned(draft, programme, own, at);

        SchedulingRun run;

        try
        {
            run = await scheduler.CreateAsync(planned, cancellationToken);
        }
        catch (DbUpdateException)
        {
            if (await reservations.FindByProgrammeAsync(reference, cancellationToken) is not { } raced)
            {
                throw;
            }

            return AlreadyReserved<ReservationSettlement>(raced);
        }

        if (run.Settled)
        {
            logger.LogInformation(
                "Reservation {Reservation} was made by hand for a broadcast that starts at {StartsAt:O}.",
                planned.Id.Value,
                planned.StartAt);
        }

        IReadOnlyList<ReservationId> alongside = run.Settled
            ? await ReserveAlongsideAsync(draft, resolution, planned, at, cancellationToken)
            : [];

        return await SettledAsync(run, planned, alongside, cancellationToken);
    }

    private async Task<IReadOnlyList<ReservationId>> ReserveAlongsideAsync(
        ReservationDraft draft,
        BroadcastResolution resolution,
        Reservation asked,
        DateTime at,
        CancellationToken cancellationToken)
    {
        HashSet<ReservationId> made = [asked.Id];
        List<ReservationId> displaced = [];

        foreach (BroadcastTarget target in resolution.Targets)
        {
            if (!await planning.NeedsReservingAlongsideAsync(target, asked.Programme.Id, cancellationToken))
            {
                continue;
            }

            Reservation segment = Planned(draft, target.Programme, target, at);
            made.Add(segment.Id);

            try
            {
                SchedulingRun beside = await scheduler.CreateAsync(segment, cancellationToken);

                displaced.AddRange(beside.Displaced);
                Tell(beside, segment, asked);
            }
            catch (DbUpdateException)
            {
                if (await reservations.FindByProgrammeAsync(target.Reference, cancellationToken) is null)
                {
                    throw;
                }
            }
        }

        return [.. displaced.Where(id => !made.Contains(id))];
    }

    private void Tell(SchedulingRun beside, Reservation segment, Reservation asked)
    {
        if (!beside.Settled)
        {
            return;
        }

        logger.LogInformation(
            "Reservation {Reservation} was made beside {Asked}, which was made by hand, for another part of the "
            + "same broadcast that starts at {StartsAt:O}.",
            segment.Id.Value,
            asked.Id.Value,
            segment.StartAt);
    }

    private static Reservation Planned(ReservationDraft draft, Programme programme, BroadcastTarget? target, DateTime at)
        => Reservation.Plan(
            ReservationId.New(),
            new ProgrammeRef(programme.NetworkId, programme.ServiceId, programme.EventId, programme.StartsAt),
            null,
            draft.Priority,
            programme.StartsAt,
            programme.EndsAt ?? programme.StartsAt + Reservation.ProvisionalLengthWhenTheEndIsNotAnnounced,
            programme.EndsAt is not null,
            draft.MarginBefore,
            draft.MarginAfter,
            ProgrammeSnapshot.Of(programme, at),
            target?.Key,
            target?.Role ?? BroadcastGroupRole.Standalone,
            at,
            draft.EncodeWhenRecorded);

    public async Task<ServiceResult<Programme, ReservationFailure>> PrimaryOfMovedAsync(
        ProgrammeId id,
        CancellationToken cancellationToken)
    {
        if (await planning.PrimaryOfMovedAsync(id, cancellationToken) is { } primary)
        {
            return ServiceResult<Programme, ReservationFailure>.Success(primary);
        }

        return ServiceResult<Programme, ReservationFailure>.Failure(
            $"Programme {ProgrammeIdText.Of(id)} is not a listing of a moved broadcast reserved elsewhere.",
            ReservationFailure.NoSuchProgramme);
    }

    public async Task<ServiceResult<ReservationSettlement, ReservationFailure>> ReviseAsync(
        ReservationId id,
        ReservationRevision revision,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(revision);

        if (await reservations.FindAsync(id, cancellationToken) is not { } reservation)
        {
            return Missing<ReservationSettlement>(id);
        }

        if (Refuses(reservation, revision.Move) is { } refusal)
        {
            return refusal;
        }

        SchedulingRun run = await scheduler.ReviseAsync(reservation, revision, cancellationToken);

        if (run.Settled)
        {
            Tell(reservation, revision);
        }

        return await SettledAsync(run, reservation, [], cancellationToken);
    }

    private void Tell(Reservation reservation, ReservationRevision revision)
    {
        if (revision.Move is ReservationMove.Cancel)
        {
            logger.LogInformation("Reservation {Reservation} was cancelled by hand.", reservation.Id.Value);

            return;
        }

        if (revision.Move is ReservationMove.Restore)
        {
            logger.LogInformation(
                "Reservation {Reservation} was brought back by hand after being cancelled.",
                reservation.Id.Value);

            return;
        }

        logger.LogInformation(
            "Reservation {Reservation} was changed by hand: {Changed}.",
            reservation.Id.Value,
            string.Join(", ", Changed(revision)));
    }

    private static IEnumerable<string> Changed(ReservationRevision revision)
    {
        if (revision.Priority is { } priority)
        {
            yield return $"priority {priority.Value}";
        }

        if (revision.MarginBefore is { } before)
        {
            yield return $"margin before {before.Value}";
        }

        if (revision.MarginAfter is { } after)
        {
            yield return $"margin after {after.Value}";
        }

        if (revision.EncodeWhenRecorded is { } encode)
        {
            yield return encode ? "encode when recorded" : "no encode when recorded";
        }
    }

    public async Task<ServiceResult<ReservationDiscarded, ReservationFailure>> DiscardAsync(
        ReservationId id,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(id);

        ReservationDiscard discard = await reservations.DiscardAsync(
            id,
            clock.GetUtcNow().UtcDateTime,
            cancellationToken);

        if (discard is ReservationDiscard.Discarded)
        {
            logger.LogInformation("Reservation {Reservation} was thrown away by hand.", id.Value);
            events.Signal(AppEventName.Reservations);
        }

        return discard switch
        {
            ReservationDiscard.Discarded => ServiceResult<ReservationDiscarded, ReservationFailure>.Success(
                new ReservationDiscarded(id)),
            ReservationDiscard.RecordingCameOfIt =>
                ServiceResult<ReservationDiscarded, ReservationFailure>.Failure(
                    $"A recording came of reservation {id.Value}, and the recording is what is kept. Throw that "
                    + "recording away first, and this reservation goes after it.",
                    ReservationFailure.RecordingCameOfIt),
            ReservationDiscard.TurningIntoARecording =>
                ServiceResult<ReservationDiscarded, ReservationFailure>.Failure(
                    $"Reservation {id.Value} has been taken up and the recording it is turning into is not "
                    + "written down yet, so there is nothing to throw away before it. Asking again once that "
                    + "recording is there says which recording to throw away first.",
                    ReservationFailure.TurningIntoARecording),
            ReservationDiscard.StillToBeRecorded =>
                ServiceResult<ReservationDiscarded, ReservationFailure>.Failure(
                    $"Reservation {id.Value} is still to be recorded. A reservation that is still standing is "
                    + "cancelled, which keeps the record of it, and a cancelled one is what is thrown away.",
                    ReservationFailure.StillToBeRecorded),
            _ => Missing<ReservationDiscarded>(id),
        };
    }

    private ServiceResult<ReservationSettlement, ReservationFailure>? Refuses(
        Reservation reservation,
        ReservationMove move)
        => reservation.RefusalToRevise(move, clock.GetUtcNow().UtcDateTime) switch
        {
            null => null,
            ReservationRevisionRefusal.AlreadyRecording => ServiceResult<ReservationSettlement, ReservationFailure>.Failure(
                $"Reservation {reservation.Id.Value} is being recorded right now. It goes on holding the tuner it "
                + "was given until the recording ends, so what to change here is the recording rather than the "
                + "reservation behind it.",
                ReservationFailure.AlreadyRecording),
            ReservationRevisionRefusal.NotCancelled => ServiceResult<ReservationSettlement, ReservationFailure>.Failure(
                $"Reservation {reservation.Id.Value} stands as {reservation.State}, and restoring brings back "
                + "one that was cancelled.",
                ReservationFailure.NotCancelled),
            ReservationRevisionRefusal.AlreadyOver => ServiceResult<ReservationSettlement, ReservationFailure>.Failure(
                $"The window reservation {reservation.Id.Value} was cancelled out of closed at "
                + $"{reservation.EffectiveEndAt:O}. Bringing it back would leave a row nothing will ever "
                + "record.",
                ReservationFailure.AlreadyOver),
            ReservationRevisionRefusal.NotStanding => ServiceResult<ReservationSettlement, ReservationFailure>.Failure(
                $"Reservation {reservation.Id.Value} stands as {reservation.State}, and only one that is still "
                + "waiting for its tuner is changed.",
                ReservationFailure.NotStanding),
            { } refusal => throw new ArgumentOutOfRangeException(
                nameof(move),
                refusal,
                "A revision is refused for a reason this service words."),
        };

    private async Task<ServiceResult<ReservationSettlement, ReservationFailure>> SettledAsync(
        SchedulingRun run,
        Reservation subject,
        IReadOnlyList<ReservationId> displacedAlongside,
        CancellationToken cancellationToken)
    {
        if (run.Refusal is SchedulingRefusal.CapacityUnknown)
        {
            return ServiceResult<ReservationSettlement, ReservationFailure>.Failure(
                "The tuners cannot be counted right now, so nothing was decided and nothing was written. A "
                + "reservation is answered as secured or contended or as having nowhere to tune, never as "
                + "something to find out later.",
                ReservationFailure.TunersCannotBeCounted);
        }

        if (!run.Settled)
        {
            return ServiceResult<ReservationSettlement, ReservationFailure>.Failure(
                "Another reservation arrived while this one was being worked out, so nothing was written. Asking "
                + "again reads the newcomer in.",
                ReservationFailure.SomethingArrivedWhileReading);
        }

        IReadOnlyList<Reservation> displaced =
        [
            .. (await HeldAsync([.. run.Displaced, .. displacedAlongside], cancellationToken))
                .OrderBy(fallen => fallen.StartAt)
                .ThenBy(fallen => fallen.Id.Value),
        ];

        if (!run.Plan.Answers(subject.Id))
        {
            return ServiceResult<ReservationSettlement, ReservationFailure>.Success(
                new ReservationSettlement(subject, null, [], displaced, run.SeatsLeftOut));
        }

        AllocationDecision decision = run.Plan.For(subject.Id);

        return ServiceResult<ReservationSettlement, ReservationFailure>.Success(
            new ReservationSettlement(
                subject,
                decision.Verdict,
                await HeldAsync(decision.Instead, cancellationToken),
                displaced,
                run.SeatsLeftOut));
    }

    private async Task<IReadOnlyList<Reservation>> HeldAsync(
        IReadOnlyList<ReservationId> named,
        CancellationToken cancellationToken)
    {
        var held = new List<Reservation>();

        foreach (ReservationId id in named.Distinct())
        {
            if (await reservations.FindAsync(id, cancellationToken) is { } reservation)
            {
                held.Add(reservation);
            }
        }

        return held;
    }

    private static ServiceResult<ReservationSettlement, ReservationFailure> Refused(
        ReservationDraft draft,
        ReservationPlanningRefusal refusal,
        ReservationPlanningConsidered considered)
        => refusal switch
        {
            ReservationPlanningRefusal.NoSuchProgramme => ServiceResult<ReservationSettlement, ReservationFailure>.Failure(
                $"The programme guide holds no {ProgrammeIdText.Of(draft.Programme)} starting at "
                + $"{draft.ProgrammeStartsAt:O}. An event id is reused, so the start it was asked for is part of "
                + "naming the broadcast rather than a detail beside it.",
                ReservationFailure.NoSuchProgramme),
            ReservationPlanningRefusal.Shadow => ServiceResult<ReservationSettlement, ReservationFailure>.Failure(
                $"Programme {ProgrammeIdText.Of(draft.Programme)} is carried as a shadow of a broadcast that "
                + "belongs to another service, so it is not the entry to record.",
                ReservationFailure.ProgrammeIsAShadow),
            ReservationPlanningRefusal.MovedDuplicate => ServiceResult<ReservationSettlement, ReservationFailure>.Failure(
                $"Programme {ProgrammeIdText.Of(draft.Programme)} is a listing of a moved broadcast that is "
                + $"reserved on {ProgrammeIdText.Of(considered.Primary!.Id)} starting at {considered.Primary.StartsAt:O}. "
                + "Reserve that listing instead, so the broadcast is recorded once.",
                ReservationFailure.ProgrammeIsAMovedDuplicate),
            ReservationPlanningRefusal.AlreadyReserved => AlreadyReserved<ReservationSettlement>(considered.Already!),
            _ => throw new ArgumentOutOfRangeException(
                nameof(refusal),
                refusal,
                "A programme is refused for a reason this service words."),
        };

    private static ServiceResult<T, ReservationFailure> Missing<T>(ReservationId id)
        => ServiceResult<T, ReservationFailure>.Failure(
            $"There is no reservation {id.Value}.",
            ReservationFailure.NoSuchReservation);

    private static ServiceResult<T, ReservationFailure> AlreadyReserved<T>(Reservation already)
        => ServiceResult<T, ReservationFailure>.Failure(
            $"That broadcast is already reserved as {already.Id.Value}, standing as {already.Standing}. A "
            + "cancellation is kept rather than deleted, so a reservation that was cancelled still holds the "
            + "place and is restored rather than made again.",
            ReservationFailure.AlreadyReserved);
}
