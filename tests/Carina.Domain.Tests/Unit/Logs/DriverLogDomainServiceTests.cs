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

    [Fact(DisplayName = "FR-002: a driver that keeps the lines of earlier boots is asked which boots it holds in a way that lets go of nothing, and its current boot is named when its lines are read")]
    public async Task ADriverThatKeepsEarlierBootsIsAskedWhichBootsItHolds()
    {
        status.Current = Connected(DriverCapabilities.Logs, DriverCapabilities.PreviousBootLogs);
        driver.LogsAnswer = (_, _) => Boots("boot-c");
        driver.BootLogsAnswer = (boot, after, _) => Answer(boot, Said(after + 1, DriverLogLevel.Information));

        DriverLogReading reading = await Reader().ReadAsync(Cancel);

        Assert.Equal(DriverLogReading.Read(1), reading);
        Assert.Equal([(0L, 1)], driver.LogAsks);
        Assert.Equal([("boot-c", 0L, DriverLogDomainService.Limit)], driver.BootLogAsks);
        Assert.Equal(new DriverLogPosition("boot-c", 1), LogSettings.DriverPositionOver(await settings.ReadAsync(Cancel)));
    }

    [Fact(DisplayName = "FR-002: the current boot read last is named and read on from its last line")]
    public async Task TheCurrentBootReadLastIsNamedAndReadOn()
    {
        status.Current = Connected(DriverCapabilities.Logs, DriverCapabilities.PreviousBootLogs);
        settings.HoldDriverPosition("boot-c", 41);
        driver.LogsAnswer = (_, _) => Boots("boot-c");
        driver.BootLogsAnswer = (boot, after, limit) => Answer(
            boot,
            [.. Enumerable.Range(1, after < 500 ? limit : 7).Select(index => Said(after + index, DriverLogLevel.Information))]);

        DriverLogReading reading = await Reader().ReadAsync(Cancel);

        Assert.Equal(DriverLogReading.Read(507), reading);
        Assert.Equal([("boot-c", 41L), ("boot-c", 541L)], driver.BootLogAsks.Select(ask => (ask.BootId, ask.After)));
        Assert.Equal(new DriverLogPosition("boot-c", 548), LogSettings.DriverPositionOver(await settings.ReadAsync(Cancel)));
    }

    [Fact(DisplayName = "FR-002: the earlier boots are read oldest first, each to its end, before the current boot")]
    public async Task EarlierBootsAreReadOldestFirstToTheirEndBeforeTheCurrentBoot()
    {
        status.Current = Connected(DriverCapabilities.Logs, DriverCapabilities.PreviousBootLogs);
        driver.LogsAnswer = (_, _) => Boots("boot-c", "boot-a", "boot-b");
        driver.BootLogsAnswer = (boot, after, _) => (boot, after) switch
        {
            ("boot-a", 0) => Answer(boot, Said(1, DriverLogLevel.Information), Said(2, DriverLogLevel.Warning)),
            ("boot-b", 0) => Answer(boot, Said(1, DriverLogLevel.Error)),
            ("boot-c", 0) => Answer(boot, Said(1, DriverLogLevel.Information)),
            _ => Answer(boot),
        };

        DriverLogReading reading = await Reader().ReadAsync(Cancel);

        Assert.Equal(DriverLogReading.Read(4), reading);
        Assert.Equal(
            [("boot-a", 0L), ("boot-a", 2L), ("boot-b", 0L), ("boot-b", 1L), ("boot-c", 0L)],
            driver.BootLogAsks.Select(ask => (ask.BootId, ask.After)));
        Assert.Equal(
            [(LineLevel.Information, "line 1"), (LineLevel.Warning, "line 2"), (LineLevel.Error, "line 1"), (LineLevel.Information, "line 1")],
            lines.Held.Select(line => (line.Level, line.Message)));
        Assert.Equal(new DriverLogPosition("boot-c", 1), LogSettings.DriverPositionOver(await settings.ReadAsync(Cancel)));
    }

    [Fact(DisplayName = "FR-002: an earlier boot that was being read is read on from its last line, and the others from their start")]
    public async Task AnEarlierBootThatWasBeingReadIsReadOnFromItsLastLine()
    {
        status.Current = Connected(DriverCapabilities.Logs, DriverCapabilities.PreviousBootLogs);
        settings.HoldDriverPosition("boot-b", 40);
        driver.LogsAnswer = (_, _) => Boots("boot-c", "boot-a", "boot-b");
        driver.BootLogsAnswer = (boot, after, _) => after is 0 || (boot, after) is ("boot-b", 40)
            ? Answer(boot, Said(after + 1, DriverLogLevel.Information))
            : Answer(boot);

        await Reader().ReadAsync(Cancel);

        Assert.Equal(
            [("boot-a", 0L), ("boot-a", 1L), ("boot-b", 40L), ("boot-b", 41L), ("boot-c", 0L)],
            driver.BootLogAsks.Select(ask => (ask.BootId, ask.After)));
    }

    [Fact(DisplayName = "FR-002: lines an earlier boot let go before they were read are counted in one warning for that boot")]
    public async Task LinesAnEarlierBootLetGoAreCountedForThatBoot()
    {
        status.Current = Connected(DriverCapabilities.Logs, DriverCapabilities.PreviousBootLogs);
        settings.HoldDriverPosition("boot-b", 40);
        driver.LogsAnswer = (_, _) => Boots("boot-c", "boot-a", "boot-b");
        driver.BootLogsAnswer = (boot, after, _) => (boot, after) switch
        {
            ("boot-a", 0) => Answer(boot, Said(12, DriverLogLevel.Information)),
            ("boot-b", 40) => Answer(boot, Said(45, DriverLogLevel.Information)),
            ("boot-c", 0) => Answer(boot, Said(1, DriverLogLevel.Information)),
            _ => Answer(boot),
        };

        await Reader().ReadAsync(Cancel);

        Assert.Equal(
            [$"11 {DriverLogDomainService.MissedLines}", "line 12", $"4 {DriverLogDomainService.MissedLines}", "line 45", "line 1"],
            lines.Held.Select(line => line.Message));
    }

    [Fact(DisplayName = "FR-006: an earlier boot that is not handed over keeps where its lines were read up to, the earlier boots after it wait, and the current boot is still read")]
    public async Task AnEarlierBootThatIsNotHandedOverLeavesTheCurrentBootRead()
    {
        status.Current = Connected(DriverCapabilities.Logs, DriverCapabilities.PreviousBootLogs);
        driver.LogsAnswer = (_, _) => Boots("boot-c", "boot-a", "boot-b");
        driver.BootLogsAnswer = (boot, after, _) => (boot, after) switch
        {
            ("boot-a", 0) => Answer(boot, Said(1, DriverLogLevel.Information), Said(2, DriverLogLevel.Information)),
            ("boot-a", _) => DriverCall<DriverLogsDto>.Unreachable("made up"),
            ("boot-c", 0) => Answer(boot, Said(1, DriverLogLevel.Information)),
            _ => Answer(boot),
        };

        DriverLogReading reading = await Reader().ReadAsync(Cancel);

        LogSettings? held = await settings.ReadAsync(Cancel);

        Assert.Equal(DriverCallOutcome.Unreachable, reading.NotHandedOverAs);
        Assert.Equal(
            [("boot-a", 0L), ("boot-a", 2L), ("boot-c", 0L)],
            driver.BootLogAsks.Select(ask => (ask.BootId, ask.After)));
        Assert.Equal(
            (new DriverLogPosition("boot-c", 1), new DriverLogPosition("boot-a", 2)),
            (LogSettings.DriverPositionOver(held), LogSettings.DriverEarlierPositionOver(held)));
    }

    [Fact(DisplayName = "FR-006: an earlier boot that is never handed over leaves the current boot's lines kept every round")]
    public async Task AnEarlierBootThatIsNeverHandedOverLeavesTheCurrentBootKeptEveryRound()
    {
        int said = 2;
        status.Current = Connected(DriverCapabilities.Logs, DriverCapabilities.PreviousBootLogs);
        driver.LogsAnswer = (_, _) => Boots("boot-c", "boot-a");
        driver.BootLogsAnswer = (boot, after, _) => boot == "boot-a"
            ? DriverCall<DriverLogsDto>.Refused(new DriverProblem("made up", []))
            : Answer(boot, [.. Enumerable.Range((int)after + 1, Math.Max(0, said - (int)after)).Select(seq => Said(seq, DriverLogLevel.Information))]);

        DriverLogReading first = await Reader().ReadAsync(Cancel);
        said = 3;
        DriverLogReading second = await Reader().ReadAsync(Cancel);

        Assert.Equal((DriverCallOutcome.Refused, DriverCallOutcome.Refused), (first.NotHandedOverAs, second.NotHandedOverAs));
        Assert.Equal(["line 1", "line 2", "line 3"], lines.Held.Select(line => line.Message));
        Assert.Equal(new DriverLogPosition("boot-c", 3), LogSettings.DriverPositionOver(await settings.ReadAsync(Cancel)));
    }

    [Fact(DisplayName = "FR-006: a driver that does not say which boots it holds leaves its lines unread")]
    public async Task ADriverThatDoesNotSayWhichBootsItHoldsLeavesItsLinesUnread()
    {
        status.Current = Connected(DriverCapabilities.Logs, DriverCapabilities.PreviousBootLogs);
        settings.HoldDriverPosition("boot-c", 3);

        DriverLogReading reading = await Reader().ReadAsync(Cancel);

        Assert.Equal(DriverCallOutcome.Unreachable, reading.NotHandedOverAs);
        Assert.Empty(driver.BootLogAsks);
        Assert.Equal(new DriverLogPosition("boot-c", 3), LogSettings.DriverPositionOver(await settings.ReadAsync(Cancel)));
    }

    [Fact(DisplayName = "FR-002: a driver that does not keep earlier boots is read as before, without naming a boot")]
    public async Task ADriverThatDoesNotKeepEarlierBootsIsReadAsBefore()
    {
        settings.HoldDriverPosition("boot-a", 3);
        driver.LogsAnswer = (after, _) => Answer("boot-a", Said(after + 1, DriverLogLevel.Information));

        await Reader().ReadAsync(Cancel);

        Assert.Equal([(3L, DriverLogDomainService.Limit)], driver.LogAsks);
        Assert.Empty(driver.BootLogAsks);
    }

    [Fact(DisplayName = "FR-002: an application that stops partway through an earlier boot reads it on from where it stopped, keeping no line twice and missing none")]
    public async Task StoppingPartwayThroughAnEarlierBootKeepsEveryLineOnce()
    {
        KeptDriverLogs kept = Keeping();
        kept.Earlier("boot-a", 600);
        kept.Current("boot-c", 3);
        kept.StopOnceWhen((boot, after) => boot == "boot-a" && after == DriverLogDomainService.Limit);

        await ReadUntilItStopsAsync();
        await Reader().ReadAsync(Cancel);

        Assert.Equal([.. KeptDriverLogs.Said("boot-a", 600), .. KeptDriverLogs.Said("boot-c", 3)], lines.Held.Select(line => line.Message));
    }

    [Fact(DisplayName = "FR-002: an application that stops after an earlier boot is read and before the current boot reads the current boot next, keeping no line twice and missing none")]
    public async Task StoppingBetweenAnEarlierBootAndTheCurrentBootKeepsEveryLineOnce()
    {
        KeptDriverLogs kept = Keeping();
        kept.Earlier("boot-a", 3);
        kept.Current("boot-c", 3);
        kept.StopOnceWhen((boot, _) => boot == "boot-c");

        await ReadUntilItStopsAsync();
        await Reader().ReadAsync(Cancel);

        Assert.Equal([.. KeptDriverLogs.Said("boot-a", 3), .. KeptDriverLogs.Said("boot-c", 3)], lines.Held.Select(line => line.Message));
    }

    [Fact(DisplayName = "FR-002: where the current boot was read up to is kept apart while earlier boots held before it are read, so an application that stops in between keeps no line twice and misses none")]
    public async Task TheCurrentBootIsReadOnFromWhereItWasAfterEarlierBootsAreRead()
    {
        KeptDriverLogs kept = Keeping();
        kept.Earlier("boot-a", 2);
        kept.Current("boot-c", 610);
        settings.HoldDriverPosition("boot-c", 600);
        kept.StopOnceWhen((boot, _) => boot == "boot-c");

        await ReadUntilItStopsAsync();
        await Reader().ReadAsync(Cancel);

        Assert.Equal(
            [.. KeptDriverLogs.Said("boot-a", 2), .. KeptDriverLogs.Said("boot-c", 610).Skip(600)],
            lines.Held.Select(line => line.Message));
        Assert.Equal(new DriverLogPosition("boot-c", 610), LogSettings.DriverPositionOver(await settings.ReadAsync(Cancel)));
    }

    [Fact(DisplayName = "FR-002: an application that stops partway through an earlier boot read after the current boot keeps where both were read up to")]
    public async Task StoppingPartwayThroughAnEarlierBootKeepsWhereTheCurrentBootWasRead()
    {
        KeptDriverLogs kept = Keeping();
        kept.Earlier("boot-a", 600);
        kept.Current("boot-c", 610);
        settings.HoldDriverPosition("boot-c", 600);
        kept.StopOnceWhen((boot, after) => boot == "boot-a" && after == DriverLogDomainService.Limit);

        await ReadUntilItStopsAsync();
        LogSettings? stopped = await settings.ReadAsync(Cancel);
        await Reader().ReadAsync(Cancel);

        Assert.Equal(
            (new DriverLogPosition("boot-c", 600), new DriverLogPosition("boot-a", DriverLogDomainService.Limit)),
            (LogSettings.DriverPositionOver(stopped), LogSettings.DriverEarlierPositionOver(stopped)));
        Assert.Equal(
            [.. KeptDriverLogs.Said("boot-a", 600), .. KeptDriverLogs.Said("boot-c", 610).Skip(600)],
            lines.Held.Select(line => line.Message));
    }

    [Fact(DisplayName = "FR-002: one round reads a bounded number of lines, and the next round reads on from there")]
    public async Task OneRoundReadsABoundedNumberOfLines()
    {
        KeptDriverLogs kept = Keeping();
        kept.Earlier("boot-a", DriverLogDomainService.MostLinesARound + 700);
        kept.Current("boot-c", 1);

        DriverLogReading first = await Reader().ReadAsync(Cancel);
        await Reader().ReadAsync(Cancel);

        Assert.Equal(DriverLogReading.Read(DriverLogDomainService.MostLinesARound), first);
        Assert.Equal(
            [.. KeptDriverLogs.Said("boot-a", DriverLogDomainService.MostLinesARound + 700), .. KeptDriverLogs.Said("boot-c", 1)],
            lines.Held.Select(line => line.Message));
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

    private KeptDriverLogs Keeping()
    {
        KeptDriverLogs kept = new();
        status.Current = Connected(DriverCapabilities.Logs, DriverCapabilities.PreviousBootLogs);
        driver.LogsAnswer = kept.Unnamed;
        driver.BootLogsAnswer = kept.Named;

        return kept;
    }

    private async Task ReadUntilItStopsAsync()
        => await Assert.ThrowsAsync<OperationCanceledException>(() => Reader().ReadAsync(Cancel));

    private static DriverCall<DriverLogsDto> Boots(string current, params string[] previous)
        => DriverCall<DriverLogsDto>.Reached(new DriverLogsDto { BootId = current, PreviousBoots = previous });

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
