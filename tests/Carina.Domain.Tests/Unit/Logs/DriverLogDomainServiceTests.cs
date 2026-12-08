using Carina.Domain.Driver;
using Carina.Domain.DriverStatus;
using Carina.Domain.Logs;
using Carina.TestSupport;

using Puppis.Contracts;

using LineLevel = Carina.Domain.Logs.LogLevel;

namespace Carina.Domain.Tests.Unit.Logs;

[Trait("Category", "Unit")]
public sealed class DriverLogDomainServiceTests
{
    private static readonly DateTimeOffset Noon = new(2031, 3, 4, 12, 0, 0, TimeSpan.Zero);

    private static readonly CancellationToken Cancel = CancellationToken.None;

    private readonly HeldDriverObservation status = new() { Current = Connected(DriverCapabilities.Logs) };

    private readonly ScriptedDriverClient driver = new();

    private readonly HeldLogSettings settings = new();

    private readonly HeldLogLines lines = new();

    [Fact(DisplayName = "FR-002: the first reading asks for the driver's lines from the start, 500 at a time, and keeps them as the driver's at the driver's time")]
    public async Task TheFirstReadingAsksFromTheStart()
    {
        driver.LogsAnswer = (_, _) => Answer("boot-a", Said(1, DriverLogLevel.Information), Said(2, DriverLogLevel.Warning));

        DriverLogReading reading = await Reader().ReadAsync(Cancel);

        Assert.Equal(DriverLogReading.Read(2), reading);
        Assert.Equal([(0L, DriverLogDomainService.Limit)], driver.LogAsks);
        Assert.Equal(500, DriverLogDomainService.Limit);
        Assert.Equal(
            [
                (LogSource.Driver, LineLevel.Information, "Made.Up.Tuning", "line 1", Noon.AddSeconds(1).UtcDateTime),
                (LogSource.Driver, LineLevel.Warning, "Made.Up.Tuning", "line 2", Noon.AddSeconds(2).UtcDateTime),
            ],
            lines.Held.Select(line => (line.Source, line.Level, line.Category, line.Message, line.WrittenAt)));
        Assert.All(lines.Held, line => Assert.Null(line.Subjects));
        Assert.Equal(new DriverLogPosition("boot-a", 2), LogSettings.DriverPositionOver(await settings.ReadAsync(Cancel)));
    }

    [Fact(DisplayName = "FR-002: a reading after the last goes on from the last line read under the same boot")]
    public async Task AReadingGoesOnFromTheLastLineRead()
    {
        settings.HoldDriverPosition("boot-a", 41);
        driver.LogsAnswer = (after, _) => Answer("boot-a", Said(after + 1, DriverLogLevel.Error));

        await Reader().ReadAsync(Cancel);

        Assert.Equal([(41L, DriverLogDomainService.Limit)], driver.LogAsks);
        Assert.Equal(["line 42"], lines.Held.Select(line => line.Message));
        Assert.Equal(new DriverLogPosition("boot-a", 42), LogSettings.DriverPositionOver(await settings.ReadAsync(Cancel)));
    }

    [Fact(DisplayName = "FR-002: when the driver has started again under another boot, its lines are read again from the start")]
    public async Task AnotherBootIsReadFromTheStart()
    {
        settings.HoldDriverPosition("boot-a", 900);
        driver.LogsAnswer = (after, _) => after is 0
            ? Answer("boot-b", Said(1, DriverLogLevel.Information), Said(2, DriverLogLevel.Information))
            : Answer("boot-b", Said(901, DriverLogLevel.Information));

        await Reader().ReadAsync(Cancel);

        Assert.Equal([(900L, DriverLogDomainService.Limit), (0L, DriverLogDomainService.Limit)], driver.LogAsks);
        Assert.Equal(["line 1", "line 2"], lines.Held.Select(line => line.Message));
        Assert.Equal(new DriverLogPosition("boot-b", 2), LogSettings.DriverPositionOver(await settings.ReadAsync(Cancel)));
    }

    [Fact(DisplayName = "FR-002: lines the driver let go before they were read are counted in one warning of the API's, before the first line read")]
    public async Task LinesLetGoAreCountedInOneWarning()
    {
        settings.HoldDriverPosition("boot-a", 10);
        driver.LogsAnswer = (_, _) => Answer("boot-a", Said(18, DriverLogLevel.Information), Said(19, DriverLogLevel.Information));

        await Reader().ReadAsync(Cancel);

        LogLine missed = lines.Held[0];
        Assert.Equal(
            (LogSource.Api, LineLevel.Warning, typeof(DriverLogDomainService).FullName, $"7 {DriverLogDomainService.MissedLines}", Noon.AddSeconds(18).UtcDateTime),
            (missed.Source, missed.Level, missed.Category, missed.Message, missed.WrittenAt));
        Assert.Equal(["line 18", "line 19"], lines.Held.Skip(1).Select(line => line.Message));
    }

    [Fact(DisplayName = "FR-002: a new boot whose first line kept is not its first counts the lines before it as let go")]
    public async Task ANewBootWhoseFirstLineIsGoneCountsTheLinesBefore()
    {
        settings.HoldDriverPosition("boot-a", 41);
        driver.LogsAnswer = (_, _) => Answer("boot-b", Said(5001, DriverLogLevel.Information));

        await Reader().ReadAsync(Cancel);

        Assert.Equal([$"5000 {DriverLogDomainService.MissedLines}", "line 5001"], lines.Held.Select(line => line.Message));
    }

    [Fact(DisplayName = "FR-002: the lines a driver let go before its lines were ever read are not counted as let go")]
    public async Task LinesLetGoBeforeAnyReadingAreNotCounted()
    {
        driver.LogsAnswer = (_, _) => Answer("boot-a", Said(5001, DriverLogLevel.Information));

        await Reader().ReadAsync(Cancel);

        Assert.Equal(["line 5001"], lines.Held.Select(line => line.Message));
        Assert.Equal(new DriverLogPosition("boot-a", 5001), LogSettings.DriverPositionOver(await settings.ReadAsync(Cancel)));
    }

    [Fact(DisplayName = "FR-002: lines that follow on from the last read are not counted as let go")]
    public async Task LinesThatFollowOnAreNotCounted()
    {
        settings.HoldDriverPosition("boot-a", 3);
        driver.LogsAnswer = (_, _) => Answer("boot-a", Said(4, DriverLogLevel.Information));

        await Reader().ReadAsync(Cancel);

        Assert.Equal(["line 4"], lines.Held.Select(line => line.Message));
    }

    [Fact(DisplayName = "FR-002: while the driver has more than one ask holds, the asking goes on from each last line until it catches up")]
    public async Task TheAskingGoesOnUntilItCatchesUp()
    {
        driver.LogsAnswer = (after, limit) => Answer(
            "boot-a",
            [.. Enumerable.Range(1, after < 1000 ? limit : 7).Select(index => Said(after + index, DriverLogLevel.Information))]);

        DriverLogReading reading = await Reader().ReadAsync(Cancel);

        Assert.Equal(DriverLogReading.Read(1007), reading);
        Assert.Equal([0L, 500L, 1000L], driver.LogAsks.Select(ask => ask.After));
        Assert.Equal(3, lines.Writes.Count);
        Assert.Equal(new DriverLogPosition("boot-a", 1007), LogSettings.DriverPositionOver(await settings.ReadAsync(Cancel)));
    }

    [Fact(DisplayName = "FR-002: a driver that answers a full page without moving on is not asked again in the same round")]
    public async Task ADriverThatDoesNotMoveOnIsNotAskedAgain()
    {
        settings.HoldDriverPosition("boot-a", 500);
        driver.LogsAnswer = (_, limit) => Answer(
            "boot-a",
            [.. Enumerable.Range(1, limit).Select(index => Said(index, DriverLogLevel.Information))]);

        await Reader().ReadAsync(Cancel);

        Assert.Single(driver.LogAsks);
    }

    [Fact(DisplayName = "FR-002: with nothing new nothing is written")]
    public async Task WithNothingNewNothingIsWritten()
    {
        settings.HoldDriverPosition("boot-a", 3);
        driver.LogsAnswer = (_, _) => Answer("boot-a");

        DriverLogReading reading = await Reader().ReadAsync(Cancel);

        Assert.Equal(DriverLogReading.Read(0), reading);
        Assert.Empty(lines.Writes);
        Assert.Equal(0, settings.PositionSaves);
    }

    [Fact(DisplayName = "FR-002: a new boot with no line yet is kept, so the next reading starts from its beginning")]
    public async Task ANewBootWithNoLineYetIsKept()
    {
        settings.HoldDriverPosition("boot-a", 3);
        driver.LogsAnswer = (_, _) => Answer("boot-b");

        await Reader().ReadAsync(Cancel);

        Assert.Empty(lines.Held);
        Assert.Equal(new DriverLogPosition("boot-b", 0), LogSettings.DriverPositionOver(await settings.ReadAsync(Cancel)));
    }

    [Theory(DisplayName = "FR-002: the driver's levels are kept as the same levels")]
    [InlineData(DriverLogLevel.Information, LineLevel.Information)]
    [InlineData(DriverLogLevel.Warning, LineLevel.Warning)]
    [InlineData(DriverLogLevel.Error, LineLevel.Error)]
    [InlineData(DriverLogLevel.Critical, LineLevel.Critical)]
    [InlineData(DriverLogLevel.Unspecified, LineLevel.Information)]
    public void TheDriversLevelsAreKeptAsTheSameLevels(DriverLogLevel said, LineLevel kept)
    {
        Assert.Equal(kept, DriverLogDomainService.LevelOf(said));
    }

    [Fact(DisplayName = "FR-002: the exception the driver wrote is kept with its line")]
    public async Task TheExceptionIsKept()
    {
        driver.LogsAnswer = (_, _) => Answer("boot-a", Said(1, DriverLogLevel.Error) with { Exception = "System.IO.IOException: made up" });

        await Reader().ReadAsync(Cancel);

        Assert.Equal("System.IO.IOException: made up", Assert.Single(lines.Held).Exception);
    }

    [Fact(DisplayName = "FR-006: a driver that is not connected is not asked, and its lines cannot be read")]
    public async Task ADriverThatIsNotConnectedIsNotAsked()
    {
        status.Current = DriverObservation.NotConnected;

        Assert.Equal(DriverLogReading.Unreadable, await Reader().ReadAsync(Cancel));
        Assert.Empty(driver.LogAsks);
    }

    [Fact(DisplayName = "FR-006: a driver that does not offer its lines is not asked, and its lines cannot be read")]
    public async Task ADriverThatDoesNotOfferItsLinesIsNotAsked()
    {
        status.Current = Connected(DriverCapabilities.Recording);

        Assert.Equal(DriverLogReading.Unreadable, await Reader().ReadAsync(Cancel));
        Assert.Empty(driver.LogAsks);
    }

    [Fact(DisplayName = "FR-006: a driver that does not answer leaves its lines unread and where they were read up to unchanged")]
    public async Task ADriverThatDoesNotAnswerLeavesThePositionUnchanged()
    {
        settings.HoldDriverPosition("boot-a", 3);

        DriverLogReading reading = await Reader().ReadAsync(Cancel);

        Assert.False(reading.Readable);
        Assert.Equal(0, reading.Lines);
        Assert.Equal(DriverCallOutcome.Unreachable, reading.NotHandedOverAs);
        Assert.Empty(lines.Held);
        Assert.Equal(new DriverLogPosition("boot-a", 3), LogSettings.DriverPositionOver(await settings.ReadAsync(Cancel)));
    }

    [Fact(DisplayName = "FR-006: a draining driver is still read")]
    public async Task ADrainingDriverIsStillRead()
    {
        status.Current = Connected(DriverCapabilities.Logs).WhileDraining();
        driver.LogsAnswer = (_, _) => Answer("boot-a", Said(1, DriverLogLevel.Information));

        Assert.Equal(DriverLogReading.Read(1), await Reader().ReadAsync(Cancel));
    }

    private static DriverObservation Connected(params string[] capabilities)
        => DriverObservation.Of(new DriverHello(DriverProtocol.Version, "boot-a", capabilities), []);

    private static DriverCall<DriverLogsDto> Answer(string bootId, params DriverLogLineDto[] said)
        => DriverCall<DriverLogsDto>.Reached(new DriverLogsDto { BootId = bootId, Lines = said });

    private static DriverLogLineDto Said(long seq, DriverLogLevel level)
        => new()
        {
            Seq = seq,
            At = Noon.AddSeconds(seq),
            Level = level,
            Category = "Made.Up.Tuning",
            Message = $"line {seq}",
        };

    private DriverLogDomainService Reader() => new(status, driver, settings, lines, new UnguardedWrites());
}
