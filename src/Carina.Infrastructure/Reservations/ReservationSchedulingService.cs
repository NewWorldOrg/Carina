using Carina.Domain.Base;
using Carina.Domain.Channels;
using Carina.Domain.Events;
using Carina.Domain.Recordings;
using Carina.Domain.Reservations;

using Microsoft.Extensions.Logging;

using Puppis.Contracts;

namespace Carina.Infrastructure.Reservations;

public sealed class ReservationSchedulingService(
    IReservationRepository reservations,
    IRecordingRepository recordings,
    ITunerCapacityDirectory seating,
    IServiceTuningDirectory tuning,
    IAtomicWrite write,
    RollingHorizon horizon,
    IAppEventPublisher events,
    TimeProvider clock,
    ILogger<ReservationSchedulingService> logger)
{
    public Task<SchedulingRun> CreateAsync(Reservation reservation, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(reservation);

        return SettleAsync([reservation], null, null, cancellationToken);
    }

    public Task<SchedulingRun> ReviseAsync(
        Reservation reservation,
        ReservationRevision revision,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(reservation);
        ArgumentNullException.ThrowIfNull(revision);

        return SettleAsync([], reservation, revision, cancellationToken);
    }

    public Task<SchedulingRun> RecalculateAsync(CancellationToken cancellationToken)
        => SettleAsync([], null, null, cancellationToken);

    public async Task<SchedulingRun> PreviewAsync(
        IReadOnlyList<Reservation> proposed,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(proposed);

        DateTime at = Moment();

        if (await seating.ReadAsync(cancellationToken) is not { } capacity)
        {
            return SchedulingRun.Refused(SchedulingRefusal.CapacityUnknown);
        }

        IReadOnlyList<Reservation> standing = await reservations.ListPendingAsync(Reaching(at), cancellationToken);
        Reservation[] considered = [.. standing, .. proposed];
        IReadOnlyDictionary<ReservationId, RecordingHold> held = await HeldAsync(cancellationToken);

        return await ResolveAsync(considered, cancellationToken) is { } selections
            ? Weigh(considered, selections, capacity, at, held)
            : SchedulingRun.Refused(SchedulingRefusal.CapacityUnknown);
    }

    private async Task<SchedulingRun> SettleAsync(
        IReadOnlyList<Reservation> joining,
        Reservation? revised,
        ReservationRevision? revision,
        CancellationToken cancellationToken)
    {
        DateTime at = Moment();

        if (await seating.ReadAsync(cancellationToken) is not { } capacity)
        {
            return SchedulingRun.Refused(SchedulingRefusal.CapacityUnknown);
        }

        IReadOnlyList<Reservation> looked = await reservations.ListPendingAsync(Reaching(at), cancellationToken);
        IReadOnlyDictionary<ReservationId, RecordingHold> held = await HeldAsync(cancellationToken);

        if (await ResolveAsync(Foreseen(looked, joining, revised), cancellationToken) is not { } selections)
        {
            return SchedulingRun.Refused(SchedulingRefusal.CapacityUnknown);
        }

        Movement made = Movement.Nothing;

        SchedulingRun written;

        try
        {
            written = await write.AllOrNothingAsync(
                async token =>
                {
                    IReadOnlyList<Reservation> standing = await reservations.ListPendingAsync(Reaching(at), token);

                    if (Foreseen(standing, joining, revised).Any(
                            reservation => !selections.ContainsKey(Naming(reservation))))
                    {
                        return SchedulingRun.Refused(SchedulingRefusal.SomethingArrivedWhileReading);
                    }

                    Reservation[] considered = revised is null
                        ? [.. standing, .. joining]
                        : Alongside(standing, joining, revised, Applied(revised, revision!));

                    SchedulingRun run = Weigh(considered, selections, capacity, at, held);

                    if (!run.Settled)
                    {
                        return run;
                    }

                    Movement movement = Apply(run.Plan, considered, at);
                    made = movement;

                    await reservations.SaveAllAsync(Touched(standing, revised), token);

                    foreach (Reservation joined in joining)
                    {
                        await reservations.AddAsync(joined, token);
                    }

                    return run.Displacing(Displaced(movement.Fell, joining, revised));
                },
                cancellationToken);
        }
        catch (ReservationMovedMeanwhileException)
        {
            return SchedulingRun.Refused(SchedulingRefusal.SomethingArrivedWhileReading);
        }

        if (!written.Settled)
        {
            return written;
        }

        Tell(made);

        if (made.Moved > 0 || joining.Count > 0 || revised is not null)
        {
            events.Signal(AppEventName.Reservations);
        }

        return written;
    }

    private void Tell(Movement made)
    {
        foreach (ReservationId unreachable in made.LostReception)
        {
            logger.LogWarning(
                "Reservation {Reservation} has nowhere to tune, so it is not recorded as things stand.",
                unreachable.Value);
        }

        foreach (ReservationId contended in made.Contended)
        {
            logger.LogWarning(
                "Reservation {Reservation} has no tuner to record on and stands contended.",
                contended.Value);
        }

        foreach (ReservationId reachable in made.RegainedReception)
        {
            logger.LogInformation("Reservation {Reservation} has somewhere to tune again.", reachable.Value);
        }

        foreach (ReservationId seated in made.Seated)
        {
            logger.LogInformation("Reservation {Reservation} has a tuner to record on again.", seated.Value);
        }
    }

    private static bool Applied(Reservation reservation, ReservationRevision revision)
    {
        if (revision.Priority is { } priority)
        {
            reservation.Reprioritise(priority);
        }

        if (revision.MarginBefore is not null || revision.MarginAfter is not null)
        {
            reservation.Remargin(
                revision.MarginBefore ?? reservation.MarginBefore,
                revision.MarginAfter ?? reservation.MarginAfter);
        }

        if (revision.EncodeWhenRecorded is { } encodeWhenRecorded)
        {
            reservation.Rewish(encodeWhenRecorded);
        }

        switch (revision.Move)
        {
            case ReservationMove.Cancel:
                reservation.Cancel(revision.Cancellation);

                return false;

            case ReservationMove.Restore:
                reservation.Restore();

                return true;

            default:
                return true;
        }
    }

    private static Reservation[] Touched(IReadOnlyList<Reservation> standing, Reservation? revised)
        => revised is null || standing.Any(held => held.Id.Equals(revised.Id))
            ? [.. standing]
            : [.. standing, revised];

    private static Reservation[] Foreseen(
        IReadOnlyList<Reservation> standing,
        IReadOnlyList<Reservation> joining,
        Reservation? revised)
        => revised is null ? [.. standing, .. joining] : [.. standing, .. joining, revised];

    private static Reservation[] Alongside(
        IReadOnlyList<Reservation> standing,
        IReadOnlyList<Reservation> joining,
        Reservation revised,
        bool stillRunning)
    {
        Reservation[] others = [.. standing.Where(held => !held.Id.Equals(revised.Id))];

        return stillRunning ? [.. others, revised, .. joining] : [.. others, .. joining];
    }

    private static ReservationId[] Displaced(
        IReadOnlyList<ReservationId> fell,
        IReadOnlyList<Reservation> joining,
        Reservation? revised)
        => [.. fell.Where(id => !id.Equals(revised?.Id) && !joining.Any(joined => joined.Id.Equals(id)))];

    private static Movement Apply(AllocationPlan plan, IReadOnlyList<Reservation> considered, DateTime at)
    {
        int moved = 0;
        List<ReservationId> fell = [];
        List<ReservationId> contended = [];
        List<ReservationId> seated = [];
        List<ReservationId> lostReception = [];
        List<ReservationId> regainedReception = [];

        foreach (Reservation reservation in considered)
        {
            ReservationState stood = reservation.State;
            bool unreachable = reservation.ReceptionUnavailable;
            AllocationVerdict verdict = plan.For(reservation.Id).Verdict;

            if (verdict is AllocationVerdict.Unreachable)
            {
                reservation.LoseReception(at);
            }
            else
            {
                reservation.RegainReception();

                if (verdict is AllocationVerdict.Contended)
                {
                    reservation.Contend();
                }
                else
                {
                    reservation.Secure();
                }
            }

            if (reservation.State != stood || reservation.ReceptionUnavailable != unreachable)
            {
                moved++;
            }

            if (stood is ReservationState.Scheduled && reservation.State is ReservationState.Conflict)
            {
                contended.Add(reservation.Id);
            }

            if (stood is ReservationState.Scheduled && !unreachable && reservation.State is ReservationState.Conflict)
            {
                fell.Add(reservation.Id);
            }

            if (stood is ReservationState.Conflict && reservation.State is ReservationState.Scheduled)
            {
                seated.Add(reservation.Id);
            }

            if (reservation.ReceptionUnavailable != unreachable)
            {
                (unreachable ? regainedReception : lostReception).Add(reservation.Id);
            }
        }

        return new Movement(moved, fell)
        {
            Contended = contended,
            Seated = seated,
            LostReception = lostReception,
            RegainedReception = regainedReception,
        };
    }

    private async Task<Dictionary<ServiceKey, TuningResolution>?> ResolveAsync(
        IReadOnlyList<Reservation> considered,
        CancellationToken cancellationToken)
    {
        Dictionary<ServiceKey, TuningResolution> resolved = [];

        foreach (Reservation reservation in considered)
        {
            ServiceKey key = Naming(reservation);

            if (resolved.ContainsKey(key))
            {
                continue;
            }

            TuningResolution resolution = await tuning.ResolveTuningAsync(
                reservation.NetworkId,
                reservation.ServiceId,
                cancellationToken);

            if (resolution.Refusal is TuningRefusal.LedgerUnreadable)
            {
                return null;
            }

            resolved.Add(key, resolution);
        }

        return resolved;
    }

    private SchedulingRun Weigh(
        IReadOnlyList<Reservation> considered,
        IReadOnlyDictionary<ServiceKey, TuningResolution> selections,
        TunerCapacity capacity,
        DateTime at,
        IReadOnlyDictionary<ReservationId, RecordingHold> held)
    {
        List<AllocationCandidate> candidates =
        [
            .. considered.Select(reservation =>
                AllocationCandidate.Of(
                    reservation,
                    selections[Naming(reservation)].Tuning,
                    held.GetValueOrDefault(reservation.Id)?.Until,
                    held.GetValueOrDefault(reservation.Id)?.Tuner)),
        ];

        return SchedulingRun.Of(
            TunerAllocationPlanner.Plan(candidates, capacity, horizon, at),
            capacity.Undetermined.Count);
    }

    private async Task<IReadOnlyDictionary<ReservationId, RecordingHold>> HeldAsync(
        CancellationToken cancellationToken)
        => RecordingHold.Of(await recordings.ListInFlightAsync(cancellationToken));

    private static ServiceKey Naming(Reservation reservation)
        => new(reservation.NetworkId.Value, reservation.ServiceId.Value);

    private static ReservationWindow Reaching(DateTime at)
        => new(at - Margin.Longest, DateTime.SpecifyKind(DateTime.MaxValue, DateTimeKind.Utc));

    private DateTime Moment() => clock.GetUtcNow().UtcDateTime;

    private readonly record struct ServiceKey(int NetworkId, int ServiceId);

    private sealed record Movement(int Moved, IReadOnlyList<ReservationId> Fell)
    {
        public static readonly Movement Nothing = new(0, []);

        public IReadOnlyList<ReservationId> Contended { get; init; } = [];

        public IReadOnlyList<ReservationId> Seated { get; init; } = [];

        public IReadOnlyList<ReservationId> LostReception { get; init; } = [];

        public IReadOnlyList<ReservationId> RegainedReception { get; init; } = [];
    }
}
