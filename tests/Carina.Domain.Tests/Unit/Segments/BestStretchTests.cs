using Carina.Domain.Segments;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class BestStretchTests
{
    [Theory(DisplayName = "the best stretch is the one whose parts add up to the most, the first of those that add up to as much, and none where nothing adds up")]
    [InlineData(new int[0], 0, 0, 0)]
    [InlineData(new[] { -1, 0, -1 }, 0, 0, 0)]
    [InlineData(new[] { -1, 1, 1, -1 }, 1, 3, 2)]
    [InlineData(new[] { 1, 1, -1, 1, 1 }, 0, 5, 3)]
    [InlineData(new[] { 1, 1, -3, 1, 1 }, 0, 2, 2)]
    [InlineData(new[] { 1, -1, 1, 1, 0, 1, 0 }, 2, 6, 3)]
    [InlineData(new[] { 1, 1, -9, 1, 1, 1 }, 3, 6, 3)]
    public void TheBestStretchAddsUpToTheMost(int[] worths, int first, int end, int worth) => Assert.Equal(new BestStretch(first, end, worth), BestStretch.Of(worths));

    [Theory(DisplayName = "each stretch ends where what follows has taken as much from it as it may lose, and what comes after is another")]
    [InlineData(new int[0], new int[0])]
    [InlineData(new[] { -1, 0, -1 }, new int[0])]
    [InlineData(new[] { 1, 1, 1, 1, -1, -1, 1, 1, 1 }, new[] { 0, 9, 5 })]
    [InlineData(new[] { 1, 1, 1, 1, -1, -1, -1, 1, 1, 1 }, new[] { 0, 4, 4, 7, 10, 3 })]
    [InlineData(new[] { 1, 1, 1, 1, -1, -1, -1, 1, 1, 1, 1, 1 }, new[] { 0, 4, 4, 7, 12, 5 })]
    [InlineData(new[] { 1, 1, 1, 1, -1, -1, 1, -1, -1, 1, 1, 1 }, new[] { 0, 4, 4, 9, 12, 3 })]
    [InlineData(new[] { 1, 1, 1, 1, -1, 0, 0, -1, 1, 1, 1, 1 }, new[] { 0, 12, 6 })]
    [InlineData(new[] { 1, -9, 1, 1, -1, -1, 1 }, new[] { 0, 1, 1, 2, 4, 2, 6, 7, 1 })]
    public void EachStretchLosesOnlySoMuch(int[] worths, int[] told)
        => Assert.Equal(told.Chunk(3).Select(stretch => new BestStretch(stretch[0], stretch[1], stretch[2])), BestStretch.Each(worths, 3));

    [Fact(DisplayName = "there are no stretches of nothing")]
    public void NothingHasNoStretches() => Assert.Throws<ArgumentNullException>(() => BestStretch.Each(null!, 3));
}
