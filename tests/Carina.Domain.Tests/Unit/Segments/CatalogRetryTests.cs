using Carina.Domain.Segments;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class CatalogRetryTests
{
    private static readonly DateTime Failed = new(2026, 10, 1, 12, 0, 0, DateTimeKind.Utc);

    [Theory(DisplayName = "a failure is tried again an hour later, twice as long after each further failure, as many times as a failed extraction is read again")]
    [InlineData(1, 1)]
    [InlineData(2, 2)]
    [InlineData(3, 4)]
    public void AFailureIsTriedAgainLaterEachTime(int failures, int hours)
    {
        Assert.Equal(Failed.AddHours(hours), CatalogRetry.After(failures, Failed));
        Assert.False(CatalogRetry.GivesUpAfter(failures));
    }

    [Fact(DisplayName = "the failure after the last try again is given up, with no time to try again")]
    public void TheFailureAfterTheLastTryIsGivenUp()
    {
        Assert.Equal(LearningExtraction.MostRetries, CatalogRetry.MostRetries);
        Assert.Null(CatalogRetry.After(CatalogRetry.MostRetries + 1, Failed));
        Assert.True(CatalogRetry.GivesUpAfter(CatalogRetry.MostRetries + 1));
    }

    [Fact(DisplayName = "a time to try again is counted from a failure in UTC, and from at least one")]
    public void ATimeToTryAgainIsCountedFromAFailureInUtc()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => CatalogRetry.After(0, Failed));
        Assert.Throws<ArgumentException>(() => CatalogRetry.After(1, DateTime.SpecifyKind(Failed, DateTimeKind.Local)));
    }
}
