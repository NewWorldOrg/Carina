using Carina.Infrastructure.Logs;

namespace Carina.Infrastructure.Tests.Unit.Infra.Logs;

[Trait("Category", "Unit")]
public sealed class ClauseTests
{
    [Theory]
    [InlineData("The driver could not be reached (AddressNotAvailable).", "The driver could not be reached (AddressNotAvailable)")]
    [InlineData("the stream ended without a byte", "the stream ended without a byte")]
    [InlineData("it waited 5 seconds. ", "it waited 5 seconds")]
    [InlineData("it was cut short...", "it was cut short...")]
    [InlineData("", "")]
    public void AReasonPutBeforeAFullStopOfTheLineLosesItsOwn(string said, string put)
        => Assert.Equal(put, Clause.WithoutFullStop(said));
}
