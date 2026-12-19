using Carina.Domain.Encodings;

namespace Carina.Domain.Tests.Unit.Encodings;

[Trait("Category", "Unit")]
public sealed class EncodeQualityAlignmentTests
{
    [Theory(DisplayName = "the lead whose pictures agree best is the one compared over the whole sample")]
    [InlineData(new[] { 30.1, 44.3, 29.8 }, 1)]
    [InlineData(new[] { 44.3, 30.1, 29.8 }, 0)]
    [InlineData(new[] { 29.8, 30.1, 44.3 }, 2)]
    public void TheLeadThatAgreesBestIsChosen(double[] lumaByLead, int lead)
        => Assert.Equal(lead, EncodeQualityAlignment.Best(lumaByLead));

    [Fact(DisplayName = "leads that agree equally well are settled for the earliest")]
    public void EqualLeadsSettleForTheEarliest()
        => Assert.Equal(0, EncodeQualityAlignment.Best([40, 40, 40]));

    [Fact(DisplayName = "an alignment is chosen among a reading for every lead, each a number")]
    public void AnAlignmentNeedsAReadingForEveryLead()
    {
        Assert.Throws<ArgumentException>(() => EncodeQualityAlignment.Best([40, 41]));
        Assert.Throws<ArgumentException>(() => EncodeQualityAlignment.Best([40, double.NaN, 41]));
    }
}
