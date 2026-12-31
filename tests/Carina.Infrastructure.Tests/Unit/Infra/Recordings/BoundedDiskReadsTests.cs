using Carina.Domain.Recordings;
using Carina.Infrastructure.Recordings;
using Carina.TestSupport;

namespace Carina.Infrastructure.Tests.Unit.Infra.Recordings;

[Trait("Category", "Unit")]
public sealed class BoundedDiskReadsTests : IDisposable
{
    private static readonly CancellationToken Cancel = CancellationToken.None;

    private static readonly OutputRoot Slow = new("shelf-a-0a1b2c3d");

    private static readonly OutputRoot Other = new("primary");

    private readonly HandTurnedClock clock = new();

    private readonly ManualResetEventSlim release = new();

    public void Dispose()
    {
        release.Set();
        release.Dispose();
    }

    [Fact(DisplayName = "a read that comes back is answered with what it read")]
    public async Task AReadThatComesBackIsAnswered()
    {
        BoundedRead<long?> read = await new BoundedDiskReads(clock).ReadAsync<long?>(Slow, () => 564, Cancel);

        Assert.Equal(new BoundedRead<long?>(true, 564), read);
    }

    [Fact(DisplayName = "a read that found nothing is answered, with nothing")]
    public async Task AReadThatFoundNothingIsAnsweredWithNothing()
    {
        BoundedRead<long?> read = await new BoundedDiskReads(clock).ReadAsync<long?>(Slow, () => null, Cancel);

        Assert.Equal(new BoundedRead<long?>(true, null), read);
    }

    [Fact(DisplayName = "a read is waited for eight seconds and no longer: one tick short it is still awaited, and at eight seconds it is unanswered")]
    public async Task AReadIsWaitedForEightSecondsAndNoLonger()
    {
        BoundedDiskReads reads = new(clock);

        Task<BoundedRead<long?>> reading = reads.ReadAsync(Slow, Held, Cancel);
        await Eventually.Happens(() => clock.Pending is 1, "the read never began waiting for its limit");
        clock.Turn(BoundedDiskReads.Longest - TimeSpan.FromTicks(1));
        bool stillAwaited = !reading.IsCompleted;
        clock.Turn(TimeSpan.FromTicks(1));
        BoundedRead<long?> read = await reading;

        Assert.Equal(TimeSpan.FromSeconds(8), BoundedDiskReads.Longest);
        Assert.True(stillAwaited);
        Assert.False(read.Answered);
        Assert.Null(read.Value);
    }

    [Fact(DisplayName = "until the read that ran out comes back, nothing more is read from that disk, and another disk is read as ever")]
    public async Task UntilTheReadThatRanOutComesBackNothingMoreIsReadFromThatDisk()
    {
        BoundedDiskReads reads = new(clock);
        await RunOutAsync(reads);
        int asked = 0;

        BoundedRead<long?> same = await reads.ReadAsync<long?>(Slow, () => ++asked, Cancel);
        BoundedRead<long?> other = await reads.ReadAsync<long?>(Other, () => 7, Cancel);

        Assert.False(same.Answered);
        Assert.Equal(0, asked);
        Assert.Equal(new BoundedRead<long?>(true, 7), other);
    }

    [Fact(DisplayName = "once the read that ran out has come back, the disk is read again")]
    public async Task OnceTheReadThatRanOutHasComeBackTheDiskIsReadAgain()
    {
        BoundedDiskReads reads = new(clock);
        await RunOutAsync(reads);
        release.Set();
        BoundedRead<long?> read = default;
        long began = Environment.TickCount64;

        while (!read.Answered && Environment.TickCount64 - began < Eventually.Patience.TotalMilliseconds)
        {
            read = await reads.ReadAsync<long?>(Slow, () => 565, Cancel);
            await Task.Yield();
        }

        Assert.Equal(new BoundedRead<long?>(true, 565), read);
    }

    [Fact(DisplayName = "a wait that is cancelled is given up as cancelled, and the read still out keeps the disk from being read")]
    public async Task AWaitThatIsCancelledIsGivenUpAndTheReadStillOutKeepsTheDiskUnread()
    {
        BoundedDiskReads reads = new(clock);
        using CancellationTokenSource cancelling = new();

        Task<BoundedRead<long?>> reading = reads.ReadAsync(Slow, Held, cancelling.Token);
        await Eventually.Happens(() => clock.Pending is 1, "the read never began waiting for its limit");
        await cancelling.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reading);
        BoundedRead<long?> after = await reads.ReadAsync<long?>(Slow, () => 564, Cancel);

        Assert.False(after.Answered);
    }

    private async Task RunOutAsync(BoundedDiskReads reads)
    {
        Task<BoundedRead<long?>> reading = reads.ReadAsync(Slow, Held, Cancel);
        await Eventually.Happens(() => clock.Pending is 1, "the read never began waiting for its limit");
        clock.Turn(BoundedDiskReads.Longest);
        await reading;
    }

    private long? Held()
    {
        release.Wait();

        return 564;
    }
}
