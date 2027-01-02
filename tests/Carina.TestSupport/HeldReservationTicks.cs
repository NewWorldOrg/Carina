using Carina.Domain.Reservations;

namespace Carina.TestSupport;

public sealed class HeldReservationTicks : IReservationRecordingContract
{
    public List<RecordingTick> Ticks { get; } = [];

    public Task<IReadOnlyList<RecordingTick>> DueAtAsync(DateTime at, TimeSpan ahead, CancellationToken cancellationToken)
        => Task.FromResult<IReadOnlyList<RecordingTick>>(
        [
            .. Ticks
                .Where(tick => tick.InFlight || (tick.EffectiveStartAt <= at + ahead && at < tick.EffectiveEndAt))
                .OrderBy(tick => tick.EffectiveStartAt),
        ]);

    public Task<bool> ClaimAsync(ReservationId id, DateTime at, CancellationToken cancellationToken)
        => Task.FromResult(false);

    public Task<bool> ReleaseAsync(ReservationId id, DateTime claimedAt, CancellationToken cancellationToken)
        => Task.FromResult(false);
}
