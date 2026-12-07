using Carina.Api.Playback;

namespace Carina.Api.Tests.Unit.App.Playback;

[Trait("Category", "Unit")]
public sealed class RangedFileTests
{
    private static readonly byte[] Written = [.. Enumerable.Range(0, 200_000).Select(index => (byte)(index % 251))];

    [Fact]
    public async Task AFileHandedOverWholeSaysSoAndCarriesNothingThrown()
    {
        using MemoryStream reading = new(Written);
        using MemoryStream writing = new();

        RangedFile.HandedOver handed = await RangedFile.HandOverAsync(reading, writing, Written.Length, CancellationToken.None);

        Assert.Equal(RangedFile.HandOverEnding.Whole, handed.Ending);
        Assert.False(handed.CutShort);
        Assert.Null(handed.Unread);
        Assert.Equal(Written, writing.ToArray());
    }

    [Fact]
    public async Task AFileThatStopsBeingReadPartWayHandsBackWhatWasThrown()
    {
        IOException thrown = new("the disk stopped answering");
        using BreaksOff reading = new(Written, RangedFile.ChunkSize, thrown);
        using MemoryStream writing = new();

        RangedFile.HandedOver handed = await RangedFile.HandOverAsync(reading, writing, Written.Length, CancellationToken.None);

        Assert.Equal(RangedFile.HandOverEnding.ReadingFailed, handed.Ending);
        Assert.True(handed.CutShort);
        Assert.Same(thrown, handed.Unread);
        Assert.Equal(RangedFile.ChunkSize, writing.Length);
    }

    [Fact]
    public async Task AReaderWhoStopsTakingTheFileIsNotTheFileFailing()
    {
        using MemoryStream reading = new(Written);
        using TakesNothing writing = new(new IOException("the connection was reset"));

        RangedFile.HandedOver handed = await RangedFile.HandOverAsync(reading, writing, Written.Length, CancellationToken.None);

        Assert.Equal(RangedFile.HandOverEnding.ReaderWentAway, handed.Ending);
        Assert.True(handed.CutShort);
        Assert.Null(handed.Unread);
    }

    [Fact]
    public async Task ARequestThatWasCalledOffIsLeftToWhoeverCalledItOff()
    {
        using MemoryStream reading = new(Written);
        using MemoryStream writing = new();
        using CancellationTokenSource calledOff = new();

        await calledOff.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => RangedFile.HandOverAsync(reading, writing, Written.Length, calledOff.Token));
    }

    [Fact]
    public async Task AFileShorterThanWhatWasAskedOfItEndsWithoutAnythingThrown()
    {
        using MemoryStream reading = new(Written);
        using MemoryStream writing = new();

        RangedFile.HandedOver handed = await RangedFile.HandOverAsync(reading, writing, Written.Length + 10, CancellationToken.None);

        Assert.Equal(RangedFile.HandOverEnding.Short, handed.Ending);
        Assert.False(handed.CutShort);
        Assert.Null(handed.Unread);
    }

    private sealed class BreaksOff(byte[] held, int after, IOException thrown) : MemoryStream(held)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
            => Position >= after
                ? ValueTask.FromException<int>(thrown)
                : base.ReadAsync(buffer[..(int)Math.Min(buffer.Length, after - Position)], cancellationToken);
    }

    private sealed class TakesNothing(IOException thrown) : MemoryStream
    {
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
            => ValueTask.FromException(thrown);
    }
}
