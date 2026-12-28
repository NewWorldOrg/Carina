using Carina.Domain.Segments;
using Carina.Infrastructure.Segments;
using Carina.Infrastructure.Tests.Fixtures.Reservations;

namespace Carina.Infrastructure.Tests.Unit.Infra.Segments;

[Trait("Category", "Unit")]
public sealed class SpareTimeTurnTests : IDisposable
{
    private static readonly CancellationToken Cancel = CancellationToken.None;

    private readonly SegmentDetectionHarness harness = new();

    public void Dispose() => harness.Dispose();

    [Fact(DisplayName = "BR-CD-006: work done in spare time is given whole, and work that fails tells its own failure")]
    public async Task WorkIsGivenWhole()
    {
        Assert.Equal((SpareTimeVerdict.Spare, "made"), await Turn().TakeAsync(_ => Task.FromResult("made"), Cancel));
        await Assert.ThrowsAsync<IOException>(() => Turn().TakeAsync<string>(_ => throw new IOException("no room is left"), Cancel));
    }

    [Fact(DisplayName = "BR-CD-006: no work is begun while a recording goes on, and work under way is stopped and waited for when one begins")]
    public async Task WorkGivesWayToARecording()
    {
        bool stopped = false;
        Task<string> Work(CancellationToken token)
        {
            harness.Recording = true;

            return Task.Delay(Timeout.Infinite, token).ContinueWith(_ => (stopped = true).ToString(), TaskScheduler.Default);
        }

        Assert.Equal((SpareTimeVerdict.Recording, null), await Turn().TakeAsync(Work, Cancel));
        Assert.True(stopped);

        stopped = false;

        Assert.Equal((SpareTimeVerdict.Recording, null), await Turn().TakeAsync(Work, Cancel));
        Assert.False(stopped);
    }

    private SpareTimeTurn Turn() => new(harness.Scopes, TimeSpan.FromMilliseconds(5), new FixedClock(SegmentDetectionHarness.Now));
}
