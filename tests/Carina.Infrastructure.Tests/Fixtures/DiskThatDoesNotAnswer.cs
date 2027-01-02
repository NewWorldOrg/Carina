using Carina.Domain.Recordings;
using Carina.Infrastructure.Recordings;
using Carina.TestSupport;

namespace Carina.Infrastructure.Tests.Fixtures;

internal sealed class DiskThatDoesNotAnswer : IDisposable
{
    private readonly HandTurnedClock clock = new();

    private readonly ManualResetEventSlim release = new();

    private DiskThatDoesNotAnswer() => Reads = new BoundedDiskReads(clock);

    public BoundedDiskReads Reads { get; }

    public static async Task<DiskThatDoesNotAnswer> OfAsync(OutputRoot disk)
    {
        DiskThatDoesNotAnswer silent = new();
        Task<BoundedRead<bool>> reading = silent.Reads.ReadAsync(disk, silent.NeverReads, CancellationToken.None);

        await Eventually.Happens(() => silent.clock.Pending is 1, "the read never began waiting for its limit");
        silent.clock.Turn(BoundedDiskReads.Longest);
        await reading;

        return silent;
    }

    public void Dispose()
    {
        release.Set();
        release.Dispose();
    }

    private bool NeverReads()
    {
        release.Wait();

        return true;
    }
}
