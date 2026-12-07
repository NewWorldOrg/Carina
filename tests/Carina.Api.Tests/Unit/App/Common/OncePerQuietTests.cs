using Carina.Api.Common;
using Carina.TestSupport;

namespace Carina.Api.Tests.Unit.App.Common;

[Trait("Category", "Unit")]
public sealed class OncePerQuietTests
{
    private static readonly DateTimeOffset Noon = new(2031, 3, 4, 12, 0, 0, TimeSpan.Zero);

    private static readonly TimeSpan Quiet = TimeSpan.FromMinutes(1);

    private readonly WoundClock clock = new(Noon);

    [Fact(DisplayName = "the same thing may be said once in the quiet span, and again once the span has passed")]
    public void TheSameThingMayBeSaidOnceInTheQuietSpan()
    {
        OncePerQuiet quiet = new(clock, Quiet, 8);

        Assert.True(quiet.MaySay("a"));
        Assert.False(quiet.MaySay("a"));

        clock.Wind(Quiet - TimeSpan.FromSeconds(1));
        Assert.False(quiet.MaySay("a"));

        clock.Wind(TimeSpan.FromSeconds(1));
        Assert.True(quiet.MaySay("a"));
    }

    [Fact(DisplayName = "another thing is not silenced by the first")]
    public void AnotherThingIsNotSilencedByTheFirst()
    {
        OncePerQuiet quiet = new(clock, Quiet, 8);

        Assert.True(quiet.MaySay("a"));
        Assert.True(quiet.MaySay("b"));
    }

    [Fact(DisplayName = "things beyond what is remembered may not be said, until those remembered are out of the quiet span")]
    public void ThingsBeyondWhatIsRememberedMayNotBeSaid()
    {
        OncePerQuiet quiet = new(clock, Quiet, 2);

        Assert.True(quiet.MaySay("a"));
        Assert.True(quiet.MaySay("b"));
        Assert.False(quiet.MaySay("c"));

        clock.Wind(Quiet);

        Assert.True(quiet.MaySay("c"));
        Assert.True(quiet.MaySay("a"));
        Assert.False(quiet.MaySay("b"));
    }
}
