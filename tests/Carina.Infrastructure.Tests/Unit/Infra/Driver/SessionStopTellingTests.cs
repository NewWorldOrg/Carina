using Carina.Domain.Driver;
using Carina.Infrastructure.Driver;
using Carina.Infrastructure.Tests.Fixtures.Thumbnails;

using Microsoft.Extensions.Logging;

using Puppis.Contracts;

namespace Carina.Infrastructure.Tests.Unit.Infra.Driver;

[Trait("Category", "Unit")]
public sealed class SessionStopTellingTests
{
    private static readonly SessionId Session = SessionId.Parse("scan-0001");

    [Fact]
    public void AStopTheDriverCouldNotBeReachedForIsAWarningWithWhatWasThrownTheSessionAndWhatItWasFor()
    {
        HeardOf<SessionStopTellingTests> heard = new();
        IOException thrown = new("the socket was not there");

        SessionStopTelling.TellIfNotReached(
            heard,
            DriverCall<SessionSnapshot>.Unreachable("the driver did not answer", thrown),
            "scan",
            Session,
            theDriverWasAlreadyLost: false);

        HeardLine line = Assert.Single(heard.Lines);

        Assert.Equal(LogLevel.Warning, line.Level);
        Assert.Same(thrown, line.Thrown);
        Assert.Equal("scan", line.Only("Purpose"));
        Assert.Equal(Session.Value, line.Only("SessionId"));
        Assert.Equal("the driver did not answer", line.Only("Failure"));
        Assert.Contains("stays with the driver until the driver ends it", line.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void AStopThatFollowsAStreamAlreadyLostToTheSameDriverIsKeptToDebug()
    {
        HeardOf<SessionStopTellingTests> heard = new();

        SessionStopTelling.TellIfNotReached(
            heard,
            DriverCall<SessionSnapshot>.Unreachable("the driver did not answer", new IOException("gone")),
            "guide",
            Session,
            theDriverWasAlreadyLost: true);

        Assert.Equal(LogLevel.Debug, Assert.Single(heard.Lines).Level);
    }

    [Fact]
    public void AStopTheDriverAnsweredSaysNothingWhetherItAgreedOrRefused()
    {
        HeardOf<SessionStopTellingTests> heard = new();

        SessionStopTelling.TellIfNotReached(
            heard,
            DriverCall<SessionSnapshot>.Reached(null),
            "logo",
            Session,
            theDriverWasAlreadyLost: false);
        SessionStopTelling.TellIfNotReached(
            heard,
            DriverCall<SessionSnapshot>.Refused(new DriverProblem("noSuchSession", [])),
            "logo",
            Session,
            theDriverWasAlreadyLost: false);

        Assert.Empty(heard.Lines);
    }
}
