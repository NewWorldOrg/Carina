using Carina.Domain.DriverStatus;

namespace Carina.TestSupport;

public sealed class HeldDriverObservation : IDriverStatusReader
{
    public DriverObservation Current { get; set; } = DriverObservation.NotConnected;

    public Task<DriverObservation> ReadAsync(CancellationToken cancellationToken) => Task.FromResult(Current);
}
