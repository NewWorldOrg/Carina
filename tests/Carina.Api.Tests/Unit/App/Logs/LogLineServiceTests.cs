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

    [Fact(DisplayName = "FR-008: the export is named for the moment it was asked for and writes the lines chosen after its heading")]
    public async Task TheExportIsNamedForTheMomentAndWritesTheLinesChosen()
    {
        lines.Hold(Line(1, LogLevel.Warning, Noon), Line(2, LogLevel.Information, Noon));

        LogExportStart start = (await Service().ExportAsync(new LogLineFilter { Levels = [LogLevelChoice.Warning] }, false, Cancel)).Data!;

        Assert.Equal(("carina-logs-20310304-210000.log", "text/plain; charset=utf-8"), (start.FileName, start.MediaType));
        Assert.EndsWith("# Redacted: no\n2031-03-04 21:00:00.000 WARN API Carina.Made.Up line 1\n# End of export: 1 lines\n", await WrittenAsync(start), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "S-4: redacting hides the hosts of the database and of the public origin, and the paths in the storage places")]
    public async Task RedactingHidesTheConfiguredHostsAndPlaces()
    {
        lines.Hold(LogLine.Rehydrate(1, Noon, LogSource.Api, LogLevel.Warning, "Carina.Made.Up", "db.example.test and tv.example.test wrote /srv/made-up/one.ts", null, null));

        LogExportStart start = (await Service().ExportAsync(new LogLineFilter(), true, Cancel)).Data!;

        Assert.EndsWith("Carina.Made.Up <host-1> and <host-2> wrote <path-1>.ts\n# End of export: 1 lines\n", await WrittenAsync(start), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "S-4: an export above the limit for refusing is refused, saying to narrow the period")]
    public async Task AnExportAboveTheLimitIsRefused()
    {
        lines.Hold(Line(1, LogLevel.Warning, Noon));

        ServiceResult<LogExportStart> refused = await Service(new LogExportLimits(1, 1)).ExportAsync(new LogLineFilter(), false, Cancel);

        Assert.False(refused.IsSuccess);
        Assert.Equal("The lines chosen come to more than 1 bytes before compression; narrow the period.", refused.ErrorMessage);
    }

    private static async Task<string> WrittenAsync(LogExportStart start)
    {
        using MemoryStream body = new();
        await start.WriteAsync(body, Cancel);

        return System.Text.Encoding.UTF8.GetString(body.ToArray());
    }

    private LogLineService Service(LogExportLimits? limits = null)
        => new(
            new LogLineDomainService(lines, new HeldEncodeJobs(), new HeldLogSubjectLabels(), new HeldLogRecordings(), clock),
            lines,
            readability,
            new HeldDriverObservation(),
            limits ?? LogExportLimits.Default,
            new LogRedactionTargets(["db.example.test", "tv.example.test"], ["/srv/made-up"]),
            clock);

    private static LogLine Line(long id, LogLevel level, DateTime at)
        => LogLine.Rehydrate(id, at, LogSource.Api, level, "Carina.Made.Up", $"line {id}", null, null);
}
