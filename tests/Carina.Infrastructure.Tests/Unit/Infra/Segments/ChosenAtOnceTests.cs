using Carina.Infrastructure.Segments;

namespace Carina.Infrastructure.Tests.Unit.Infra.Segments;

[Trait("Category", "Unit")]
public sealed class ChosenAtOnceTests
{
    [Fact(DisplayName = "a call made while nobody waits is there for the next who does, and several of them are one")]
    public async Task ACallMadeWhileNobodyWaitsIsKept()
    {
        ChosenAtOnce told = new();

        told.Tell();
        told.Tell();

        await told.WaitAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(15));
        Assert.True(told.TryTake());
        Assert.False(told.TryTake());
        Assert.False(told.WaitAsync(CancellationToken.None).IsCompleted);
    }

    [Fact(DisplayName = "a wait given up takes no call away")]
    public async Task AWaitGivenUpTakesNoCallAway()
    {
        ChosenAtOnce told = new();
        using CancellationTokenSource giving = new();
        Task waiting = told.WaitAsync(giving.Token);

        await giving.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
        told.Tell();

        Assert.True(told.TryTake());
    }
}
