using Carina.Domain.Logs;
using Carina.TestSupport;

namespace Carina.Domain.Tests.Unit.Logs;

[Trait("Category", "Unit")]
public sealed class LogRetentionDomainServiceTests
{
    private static readonly DateTime Noon = new(2031, 3, 4, 12, 0, 0, DateTimeKind.Utc);

    private static readonly CancellationToken Cancel = CancellationToken.None;

    private readonly HeldLogSettings settings = new();

    private readonly HeldLogLines lines = new();

    private readonly HandTurnedClock clock = new(new DateTimeOffset(Noon));

    [Fact(DisplayName = "FR-007: with no row held nothing is forgotten")]
    public async Task WithNoRowHeldNothingIsForgotten()
    {
        lines.Hold(Line(Noon.AddYears(-5)));

        Assert.Equal(0, await Retention().ForgetExpiredAsync(Cancel));
        Assert.Single(lines.Held);
        Assert.Empty(lines.Forgettings);
    }

    [Fact(DisplayName = "FR-007: kept without an end nothing is forgotten")]
    public async Task KeptWithoutAnEndNothingIsForgotten()
    {
        settings.Hold(null);
        lines.Hold(Line(Noon.AddYears(-5)));

        Assert.Equal(0, await Retention().ForgetExpiredAsync(Cancel));
        Assert.Single(lines.Held);
    }

    [Fact(DisplayName = "FR-007: the lines written before the days kept are forgotten, and the line written exactly that long ago is kept")]
    public async Task TheLinesWrittenBeforeTheDaysKeptAreForgotten()
    {
        settings.Hold(7);
        LogLine onTheEdge = Line(Noon.AddDays(-7));
        LogLine recent = Line(Noon.AddDays(-1));
        lines.Hold(Line(Noon.AddDays(-7).AddTicks(-1)), onTheEdge, recent, Line(Noon.AddDays(-30)));

        Assert.Equal(2, await Retention().ForgetExpiredAsync(Cancel));
        Assert.Equal([onTheEdge, recent], lines.Held);
    }

    [Theory(DisplayName = "FR-007: a span that is not offered is refused and nothing is saved or forgotten")]
    [InlineData(0)]
    [InlineData(14)]
    [InlineData(-30)]
    public async Task ASpanThatIsNotOfferedIsRefused(int days)
    {
        settings.Hold(30);
        lines.Hold(Line(Noon.AddYears(-1)));

        LogRetentionChange change = await Retention().ChangeAsync(days, Cancel);

        Assert.True(change.IsRefused);
        Assert.Equal((0, 30), (settings.Saves, LogSettings.RetentionDaysOver(await settings.ReadAsync(Cancel))));
        Assert.Single(lines.Held);
    }

    [Fact(DisplayName = "FR-007: shortening the span forgets the lines past it at once")]
    public async Task ShorteningTheSpanForgetsTheLinesPastItAtOnce()
    {
        settings.Hold(90);
        LogLine recent = Line(Noon.AddDays(-2));
        lines.Hold(Line(Noon.AddDays(-60)), recent);

        LogRetentionChange change = await Retention().ChangeAsync(30, Cancel);

        Assert.False(change.IsRefused);
        Assert.Equal((30, 1), (change.Settings!.RetentionDays, change.Forgotten));
        Assert.Equal(30, LogSettings.RetentionDaysOver(await settings.ReadAsync(Cancel)));
        Assert.Equal([recent], lines.Held);
    }

    [Fact(DisplayName = "FR-007: giving an end to lines kept without one forgets the lines past it at once")]
    public async Task GivingAnEndForgetsTheLinesPastItAtOnce()
    {
        LogLine recent = Line(Noon.AddDays(-2));
        lines.Hold(Line(Noon.AddDays(-400)), recent);

        LogRetentionChange change = await Retention().ChangeAsync(365, Cancel);

        Assert.Equal(1, change.Forgotten);
        Assert.Equal([recent], lines.Held);
    }

    [Theory(DisplayName = "FR-007: lengthening the span, or keeping it as it was, forgets nothing at once")]
    [InlineData(7, 30)]
    [InlineData(30, 30)]
    [InlineData(30, null)]
    public async Task LengtheningTheSpanForgetsNothingAtOnce(int before, int? after)
    {
        settings.Hold(before);
        lines.Hold(Line(Noon.AddDays(-before - 1)));

        LogRetentionChange change = await Retention().ChangeAsync(after, Cancel);

        Assert.Equal((after, 0), (change.Settings!.RetentionDays, change.Forgotten));
        Assert.Equal(after, LogSettings.RetentionDaysOver(await settings.ReadAsync(Cancel)));
        Assert.Single(lines.Held);
        Assert.Empty(lines.Forgettings);
    }

    private LogRetentionDomainService Retention() => new(settings, lines, clock);

    private static LogLine Line(DateTime at)
        => LogLine.Write(at, LogSource.Api, LogLevel.Information, "Made.Up.Category", "A made-up line.", null, []);
}
