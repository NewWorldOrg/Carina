using Carina.TestSupport;

namespace Carina.Infrastructure.Tests.Support;

[Trait("Category", "Unit")]
public sealed class PacedStreamTests
{
    [Fact(DisplayName = "allowing more of a stream whose reader has let it go does not fail and says so")]
    public async Task AllowingMoreAfterTheReaderLetTheStreamGoSaysThatNobodyReadsIt()
    {
        PacedStream held = PacedStream.InChunksOf([1, 2, 3], 1);
        await held.DisposeAsync();

        Assert.False(held.Allow(2));
    }

    [Fact(DisplayName = "a stream that is still being read hands over as many chunks as it is allowed")]
    public async Task AStreamStillBeingReadHandsOverWhatItIsAllowed()
    {
        await using PacedStream held = PacedStream.InChunksOf([1, 2, 3], 1);
        byte[] read = new byte[3];

        Assert.True(held.Allow(2));
        Assert.Equal(1, await held.ReadAsync(read.AsMemory(0)));
        Assert.Equal(1, await held.ReadAsync(read.AsMemory(1)));
        Assert.Equal([1, 2, 0], read);
    }
}
