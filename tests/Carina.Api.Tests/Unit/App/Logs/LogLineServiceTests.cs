using Carina.Api.Common;
using Carina.Api.Services;
using Carina.Domain.Logs;
using Carina.Infrastructure.Logs;
using Carina.TestSupport;

namespace Carina.Api.Tests.Unit.App.Logs;

[Trait("Category", "Unit")]
public sealed class LogLineServiceTests
{
    private static readonly DateTime Noon = new(2031, 3, 4, 12, 0, 0, DateTimeKind.Utc);

    private static readonly CancellationToken Cancel = CancellationToken.None;

    private readonly HeldLogLines lines = new();

    private readonly DriverLogReadability readability = new();

    private readonly HandTurnedClock clock = new(new DateTimeOffset(Noon));

    [Fact(DisplayName = "FR-006: the last 24 hours of errors, critical lines among them, and warnings are counted, with whether the driver's lines are read")]
    public async Task TheLastDayIsCounted()
    {
        lines.Hold(
            Line(1, LogLevel.Error, Noon.AddHours(-24).AddTicks(-1)),
            Line(2, LogLevel.Error, Noon.AddHours(-24)),
            Line(3, LogLevel.Critical, Noon.AddHours(-1)),
            Line(4, LogLevel.Warning, Noon),
            Line(5, LogLevel.Information, Noon));
        readability.Record(DriverLogReading.Read(0));

        ServiceResult<LogSummaryRead> read = await Service().SummaryAsync(Cancel);

        Assert.Equal(new LogSummaryRead(2, 1, true), read.Data);
    }

    [Fact(DisplayName = "FR-006: before the driver's lines are read they are said to be unreadable")]
    public async Task BeforeTheDriversLinesAreReadTheyAreUnreadable()
    {
        Assert.False((await Service().SummaryAsync(Cancel)).Data!.DriverReadable);
    }

    [Fact(DisplayName = "FR-008: the export is named for the moment it was asked for and holds the lines chosen")]
    public async Task TheExportIsNamedForTheMomentAndHoldsTheLinesChosen()
    {
        lines.Hold(Line(1, LogLevel.Warning, Noon), Line(2, LogLevel.Information, Noon));

        LogExportFile file = (await Service().ExportAsync(new LogLineFilter { Levels = [LogLevelChoice.Warning] }, Cancel)).Data!;

        Assert.Equal("logs-20310304-210000.txt", file.FileName);
        Assert.Equal("2031-03-04 21:00:00.000 WARN API Carina.Made.Up line 1\n", System.Text.Encoding.UTF8.GetString(file.Content));
    }

    private LogLineService Service()
        => new(new LogLineDomainService(lines, new HeldEncodeJobs(), new HeldLogSubjectLabels()), lines, readability, clock);

    private static LogLine Line(long id, LogLevel level, DateTime at)
        => LogLine.Rehydrate(id, at, LogSource.Api, level, "Carina.Made.Up", $"line {id}", null, null);
}
