using Carina.Domain.Encodings;

namespace Carina.Domain.Tests.Unit.Encodings;

[Trait("Category", "Unit")]
public sealed class EncodeQualitySearchTests
{
    [Fact(DisplayName = "a search begins in the middle of the range it looks through")]
    public void ASearchBeginsInTheMiddle()
    {
        EncodeQualitySearch search = EncodeQualitySearch.Begin();

        Assert.Equal(26, search.Next);
        Assert.Null(search.Chosen);
        Assert.False(search.ReachedTheBaseline);
    }

    [Theory(DisplayName = "the coarsest value that holds on both samples is chosen, wherever in the range it lies")]
    [InlineData(18)]
    [InlineData(19)]
    [InlineData(22)]
    [InlineData(24)]
    [InlineData(26)]
    [InlineData(27)]
    [InlineData(33)]
    [InlineData(34)]
    public void TheCoarsestValueThatHoldsIsChosen(int coarsestThatHolds)
    {
        (EncodeQualitySearch search, List<int> tried) = Searched(quantiser => quantiser <= coarsestThatHolds ? [0.1, -0.3] : [0.1, -0.31]);

        EncodeQualityTrial chosen = Assert.IsType<EncodeQualityTrial>(search.Chosen);

        Assert.Equal(coarsestThatHolds, chosen.Quantiser);
        Assert.True(search.ReachedTheBaseline);
        Assert.Null(search.Next);
        Assert.InRange(tried.Count, 1, 5);
        Assert.Equal(tried.Distinct().Count(), tried.Count);
    }

    [Fact(DisplayName = "when nothing in the range holds the finest value is chosen, having been tried, and the search says the baseline was not reached")]
    public void WhenNothingHoldsTheFinestValueIsChosen()
    {
        (EncodeQualitySearch search, List<int> tried) = Searched(_ => [-0.5, -0.4]);

        EncodeQualityTrial chosen = Assert.IsType<EncodeQualityTrial>(search.Chosen);

        Assert.Equal(EncodeQualitySearch.Finest, chosen.Quantiser);
        Assert.Contains(EncodeQualitySearch.Finest, tried);
        Assert.False(search.ReachedTheBaseline);
    }

    [Theory(DisplayName = "a value holds only when every sample stands within the tolerance of the baseline")]
    [InlineData(-0.3, -0.3, true)]
    [InlineData(0.4, 0.2, true)]
    [InlineData(-0.31, 0.5, false)]
    [InlineData(0.5, -0.31, false)]
    public void AValueHoldsOnlyWhenEverySampleDoes(double first, double second, bool holds)
        => Assert.Equal(holds, new EncodeQualityTrial(24, [first, second], 0.6, 12).Holds);

    [Fact(DisplayName = "a search refuses a trial it did not ask for")]
    public void ASearchRefusesATrialItDidNotAskFor()
        => Assert.Throws<ArgumentException>(() => EncodeQualitySearch.Begin().After(new EncodeQualityTrial(24, [0, 0], 0.6, 12)));

    [Fact(DisplayName = "a search that has chosen asks for nothing more and refuses another trial")]
    public void ASearchThatHasChosenRefusesAnotherTrial()
    {
        (EncodeQualitySearch search, _) = Searched(_ => [0, 0]);

        Assert.Null(search.Next);
        Assert.Throws<ArgumentException>(() => search.After(new EncodeQualityTrial(34, [0, 0], 0.6, 12)));
    }

    [Theory(DisplayName = "the distance from the baseline is kept to the two places the reading itself has")]
    [InlineData(44.06, 44.36, -0.3)]
    [InlineData(44.05, 44.36, -0.31)]
    [InlineData(44.75, 44.36, 0.39)]
    [InlineData(42.29, 42.29, 0)]
    public void TheDistanceFromTheBaselineIsKeptToTwoPlaces(double made, double baseline, double delta)
        => Assert.Equal(delta, EncodeQualitySearch.Delta(made, baseline));

    [Fact(DisplayName = "a reading that is no number is no distance")]
    public void AReadingThatIsNoNumberIsNoDistance()
        => Assert.Throws<ArgumentException>(() => EncodeQualitySearch.Delta(double.PositiveInfinity, 44));

    private static (EncodeQualitySearch Search, List<int> Tried) Searched(Func<int, double[]> deltas)
    {
        EncodeQualitySearch search = EncodeQualitySearch.Begin();
        List<int> tried = [];

        while (search.Next is { } quantiser)
        {
            tried.Add(quantiser);
            search = search.After(new EncodeQualityTrial(quantiser, deltas(quantiser), 0.6, 12));
        }

        return (search, tried);
    }
}
