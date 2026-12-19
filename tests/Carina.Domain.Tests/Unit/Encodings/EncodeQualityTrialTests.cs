using Carina.Domain.Encodings;

namespace Carina.Domain.Tests.Unit.Encodings;

[Trait("Category", "Unit")]
public sealed class EncodeQualityTrialTests
{
    [Theory(DisplayName = "a trial is made inside the range the search looks through")]
    [InlineData(17)]
    [InlineData(35)]
    public void ATrialIsMadeInsideTheRange(int quantiser)
        => Assert.Throws<ArgumentOutOfRangeException>(() => new EncodeQualityTrial(quantiser, [0, 0], 0.6, 12));

    [Fact(DisplayName = "a trial names a distance for each sample, no more and no fewer, each a number")]
    public void ATrialNamesADistanceForEachSample()
    {
        Assert.Throws<ArgumentException>(() => new EncodeQualityTrial(24, [0], 0.6, 12));
        Assert.Throws<ArgumentException>(() => new EncodeQualityTrial(24, [0, 0, 0], 0.6, 12));
        Assert.Throws<ArgumentException>(() => new EncodeQualityTrial(24, [0, double.NaN], 0.6, 12));
    }

    [Fact(DisplayName = "a trial has a size beside the baseline's and took no less than no time")]
    public void ATrialHasASizeAndTookTime()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new EncodeQualityTrial(24, [0, 0], 0, 12));
        Assert.Throws<ArgumentOutOfRangeException>(() => new EncodeQualityTrial(24, [0, 0], double.NaN, 12));
        Assert.Throws<ArgumentOutOfRangeException>(() => new EncodeQualityTrial(24, [0, 0], 0.6, -1));
    }

    [Fact(DisplayName = "a trial keeps its own copy of the distances it was given")]
    public void ATrialKeepsItsOwnCopy()
    {
        double[] given = [0.1, 0.2];
        var trial = new EncodeQualityTrial(24, given, 0.6, 12);

        given[0] = -9;

        Assert.Equal([0.1, 0.2], trial.Deltas);
    }
}
