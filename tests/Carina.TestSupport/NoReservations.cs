using Carina.Domain.Base;
using Carina.Domain.Programmes;
using Carina.Domain.Reservations;
using Carina.Domain.Rules;

namespace Carina.TestSupport;

public sealed class NoReservations : IReservationRepository
{
    private const string Empty = "Nothing is reserved in this ledger.";

    public Task<Reservation?> FindAsync(ReservationId id, CancellationToken cancellationToken)
        => Task.FromResult<Reservation?>(null);

    public Task<Reservation?> FindByProgrammeAsync(ProgrammeRef programme, CancellationToken cancellationToken)
        => Task.FromResult<Reservation?>(null);

    public Task<IReadOnlyList<Reservation>> ListPendingAsync(ReservationWindow window, CancellationToken cancellationToken)
        => Task.FromResult<IReadOnlyList<Reservation>>([]);

    public Task<IReadOnlyList<Reservation>> ListClaimedOverAsync(ReservationWindow window, CancellationToken cancellationToken)
        => Task.FromResult<IReadOnlyList<Reservation>>([]);

    public Task<IReadOnlyList<Reservation>> ListForRuleAsync(RuleId ruleId, CancellationToken cancellationToken)
        => Task.FromResult<IReadOnlyList<Reservation>>([]);

    public Task<IReadOnlyList<Reservation>> ListForBroadcastGroupAsync(
        BroadcastGroupKey key,
        CancellationToken cancellationToken)
        => Task.FromResult<IReadOnlyList<Reservation>>([]);

    public Task<IReadOnlyList<ReservationAwaitingOutcome>> ListAwaitingOutcomeAsync(
        DateTime through,
        CancellationToken cancellationToken)
        => Task.FromResult<IReadOnlyList<ReservationAwaitingOutcome>>([]);

    public Task<PaginatedList<Reservation>> ListAsync(ReservationQuery query, CancellationToken cancellationToken)
        => throw new NotSupportedException(Empty);

    public Task<ReservationHealth> HealthAsync(DateTime at, CancellationToken cancellationToken)
        => throw new NotSupportedException(Empty);

    public Task AddAsync(Reservation reservation, CancellationToken cancellationToken)
        => throw new NotSupportedException(Empty);

    public Task SaveAsync(Reservation reservation, CancellationToken cancellationToken)
        => throw new NotSupportedException(Empty);

    public Task SaveAllAsync(IReadOnlyList<Reservation> reservations, CancellationToken cancellationToken)
        => throw new NotSupportedException(Empty);

    public Task WithdrawAsync(IReadOnlyList<Reservation> reservations, CancellationToken cancellationToken)
        => throw new NotSupportedException(Empty);

    public Task<ReservationDiscard> DiscardAsync(ReservationId id, DateTime at, CancellationToken cancellationToken)
        => throw new NotSupportedException(Empty);
}
