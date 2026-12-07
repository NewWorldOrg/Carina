using Carina.Api.Common;
using Carina.Api.Services;
using Carina.Api.Tests.Support;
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

    private readonly RecordedStartup log = new();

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

    [Fact(DisplayName = "FR-007: shortening how long the lines are kept is written down with the days and how many lines were forgotten")]
    public async Task ShorteningIsWrittenDownWithTheDaysAndHowManyWereForgotten()
    {
        settings.Hold(30);
        lines.Hold(Line(Noon.AddDays(-8)), Line(Noon.AddDays(-9)), Line(Noon.AddDays(-6)));

        await Service().ChangeRetentionAsync(7, Cancel);

        SaidLine said = Assert.Single(log.Everything);

        Assert.Equal(
            (
                typeof(LogSettingsService).FullName,
                Microsoft.Extensions.Logging.LogLevel.Information,
                "Log lines are kept for 7 day(s) from now on; 2 older line(s) were forgotten.",
                string.Empty),
            (said.Category, said.Level, said.Text, said.Thrown));
        Assert.Equal(("7", "2"), (said.Only("Days"), said.Only("Forgotten")));
    }

    [Fact(DisplayName = "FR-007: choosing to keep the lines without an end is written down as that")]
    public async Task ChoosingNoEndIsWrittenDownAsThat()
    {
        settings.Hold(7);

        await Service().ChangeRetentionAsync(null, Cancel);

        SaidLine said = Assert.Single(log.Everything);

        Assert.Equal(
            (Microsoft.Extensions.Logging.LogLevel.Information, "Log lines are kept without an end from now on.", string.Empty),
            (said.Level, said.Text, said.Thrown));
    }

    [Fact(DisplayName = "FR-007: a span that was refused is not written down as a change")]
    public async Task ASpanThatWasRefusedIsNotWrittenDownAsAChange()
    {
        settings.Hold(30);

        await Service().ChangeRetentionAsync(14, Cancel);

        Assert.Empty(log.Everything);
    }

    private LogSettingsService Service()
        => new(settings, new LogRetentionDomainService(settings, lines, clock), log.For<LogSettingsService>());

    private static LogLine Line(DateTime at)
        => LogLine.Write(at, LogSource.Api, LogLevel.Information, "Carina.Made.Up.Category", "A made-up line.", null, []);
}
