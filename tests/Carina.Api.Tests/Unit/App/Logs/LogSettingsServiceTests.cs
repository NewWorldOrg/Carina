using Carina.Api.Common;
using Carina.Api.Services;
using Carina.Domain.Logs;
using Carina.TestSupport;

namespace Carina.Api.Tests.Unit.App.Logs;

[Trait("Category", "Unit")]
public sealed class LogSettingsServiceTests
{
    private static readonly DateTime Noon = new(2031, 3, 4, 12, 0, 0, DateTimeKind.Utc);

    private static readonly CancellationToken Cancel = CancellationToken.None;

    private readonly HeldLogSettings settings = new();

    private readonly HeldLogLines lines = new();

    private readonly HandTurnedClock clock = new(new DateTimeOffset(Noon));

    [Fact(DisplayName = "FR-007: with nothing chosen the lines are read as kept without an end")]
    public async Task WithNothingChosenTheLinesAreKeptWithoutAnEnd()
    {
        ServiceResult<LogSettingsRead> read = await Service().ReadAsync(Cancel);

        Assert.True(read.IsSuccess);
        Assert.Equal(new LogSettingsRead(null), read.Data);
    }

    [Fact(DisplayName = "FR-007: the days chosen are read back")]
    public async Task TheDaysChosenAreReadBack()
    {
        settings.Hold(90);

        Assert.Equal(new LogSettingsRead(90), (await Service().ReadAsync(Cancel)).Data);
    }

    [Fact(DisplayName = "FR-007: shortening how long the lines are kept answers the new span and forgets the lines past it at once")]
    public async Task ShorteningAnswersTheNewSpanAndForgetsAtOnce()
    {
        settings.Hold(30);
        LogLine recent = Line(Noon.AddDays(-6));
        lines.Hold(Line(Noon.AddDays(-8)), recent);

        ServiceResult<LogSettingsRead> changed = await Service().ChangeRetentionAsync(7, Cancel);

        Assert.True(changed.IsSuccess);
        Assert.Equal(new LogSettingsRead(7), changed.Data);
        Assert.Equal([recent], lines.Held);
        Assert.Equal(new LogSettingsRead(7), (await Service().ReadAsync(Cancel)).Data);
    }

    [Fact(DisplayName = "FR-007: choosing to keep the lines without an end answers so and forgets nothing")]
    public async Task ChoosingNoEndForgetsNothing()
    {
        settings.Hold(7);
        lines.Hold(Line(Noon.AddDays(-30)));

        ServiceResult<LogSettingsRead> changed = await Service().ChangeRetentionAsync(null, Cancel);

        Assert.Equal(new LogSettingsRead(null), changed.Data);
        Assert.Single(lines.Held);
    }

    [Fact(DisplayName = "FR-007: a span that is not offered is refused, saying which are, and nothing changes")]
    public async Task ASpanThatIsNotOfferedIsRefused()
    {
        settings.Hold(30);
        lines.Hold(Line(Noon.AddDays(-60)));

        ServiceResult<LogSettingsRead> refused = await Service().ChangeRetentionAsync(14, Cancel);

        Assert.False(refused.IsSuccess);
        Assert.Equal("Log lines are kept for 7, 30, 90, 180, 365 days, or without an end.", refused.ErrorMessage);
        Assert.Equal((0, 30), (settings.Saves, LogSettings.RetentionDaysOver(await settings.ReadAsync(Cancel))));
        Assert.Single(lines.Held);
    }

    private LogSettingsService Service() => new(settings, new LogRetentionDomainService(settings, lines, clock));

    private static LogLine Line(DateTime at)
        => LogLine.Write(at, LogSource.Api, LogLevel.Information, "Carina.Made.Up.Category", "A made-up line.", null, []);
}
