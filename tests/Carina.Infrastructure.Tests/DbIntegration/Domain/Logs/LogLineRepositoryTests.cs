using Carina.Domain.Logs;
using Carina.Infrastructure.Persistence;
using Carina.Infrastructure.Persistence.Configurations;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Npgsql;

namespace Carina.Infrastructure.Tests.DbIntegration.Domain.Logs;

[Trait("Category", "DbIntegration")]
public sealed class LogLineRepositoryTests(MigratedRepositoryDatabase database)
    : IClassFixture<MigratedRepositoryDatabase>, IAsyncLifetime
{
    private const string Recording = "0123456789abcdef0123456789abcdef";

    private const string Job = "fedcba9876543210fedcba9876543210";

    private static readonly DateTime Noon = new(2031, 3, 4, 12, 0, 0, DateTimeKind.Utc);

    private static readonly CancellationToken Cancel = CancellationToken.None;

    private readonly ServiceProvider container = database.Infrastructure();

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync() => await container.DisposeAsync();

    [Fact(DisplayName = "FR-001: lines are written in the order given, numbered upwards, and read back as they were said")]
    public async Task LinesAreWrittenInOrderAndReadBackAsSaid()
    {
        await ClearAsync();
        LogLine first = LogLine.Write(
            Noon,
            LogSource.Api,
            LogLevel.Error,
            "Carina.Made.Up.Category",
            "A made-up line naming a recording and a job.",
            "System.InvalidOperationException: A made-up failure.",
            [new LogSubject(LogSubjectKind.Recording, Recording), new LogSubject(LogSubjectKind.EncodeJob, Job)]);
        LogLine second = LogLine.Write(Noon.AddMilliseconds(1), LogSource.Driver, LogLevel.Critical, "Made.Up.Driver", "A made-up line.", null, []);

        await AddAsync(first, second);

        IReadOnlyList<LogLine> held = await HeldAsync();
        Assert.Equal(2, held.Count);
        Assert.True(held[0].Id < held[1].Id);
        Assert.Equal(
            (Noon, LogSource.Api, LogLevel.Error, "Carina.Made.Up.Category", first.Message, first.Exception),
            (held[0].WrittenAt, held[0].Source, held[0].Level, held[0].Category, held[0].Message, held[0].Exception));
        Assert.Equal(first.Subjects!, held[0].Subjects!);
        Assert.Equal((LogSource.Driver, LogLevel.Critical, (string?)null, (IReadOnlyList<LogSubject>?)null), (held[1].Source, held[1].Level, held[1].Exception, held[1].Subjects));
        Assert.Equal(0, first.Id);
    }

    [Fact(DisplayName = "FR-001: the source and the level are kept as their names, and the subjects as a list of kinds and numbers")]
    public async Task TheSourceAndTheLevelAreKeptAsTheirNames()
    {
        await ClearAsync();
        await AddAsync(LogLine.Write(
            Noon,
            LogSource.Api,
            LogLevel.Warning,
            "Carina.Made.Up.Category",
            "A made-up line.",
            null,
            [new LogSubject(LogSubjectKind.EncodeJob, Job), new LogSubject(LogSubjectKind.Reservation, "1")]));

        Assert.Equal(
            $$"""Api Warning [{"id": "{{Job}}", "kind": "encodeJob"}, {"id": "1", "kind": "reservation"}]""",
            await ScalarAsync($"SELECT source || ' ' || level || ' ' || subjects::text FROM {LogLineConfiguration.TableName}"));
    }

    [Fact(DisplayName = "FR-001: the lines that name a recording are found through the subjects")]
    public async Task TheLinesThatNameARecordingAreFoundThroughTheSubjects()
    {
        await ClearAsync();
        await AddAsync(
            LogLine.Write(Noon, LogSource.Api, LogLevel.Information, "Carina.Made.Up.Category", "Names the recording.", null, [new LogSubject(LogSubjectKind.Recording, Recording)]),
            LogLine.Write(Noon, LogSource.Api, LogLevel.Information, "Carina.Made.Up.Category", "Names the job.", null, [new LogSubject(LogSubjectKind.EncodeJob, Recording)]),
            LogLine.Write(Noon, LogSource.Api, LogLevel.Information, "Carina.Made.Up.Category", "Names nothing.", null, []));

        Assert.Equal(
            "Names the recording.",
            await ScalarAsync($$"""SELECT string_agg(message, ' ') FROM {{LogLineConfiguration.TableName}} WHERE subjects @> '[{"kind": "recording", "id": "{{Recording}}"}]'"""));
    }

    [Fact(DisplayName = "FR-007: the lines written before a moment are forgotten, and the line written at that moment is kept")]
    public async Task TheLinesWrittenBeforeAMomentAreForgotten()
    {
        await ClearAsync();
        await AddAsync(Line(Noon.AddTicks(-10)), Line(Noon), Line(Noon.AddDays(1)), Line(Noon.AddYears(-1)));

        await using AsyncServiceScope forgetting = container.CreateAsyncScope();
        int forgotten = await Lines(forgetting).ForgetWrittenBeforeAsync(Noon, Cancel);

        Assert.Equal(2, forgotten);
        Assert.Equal([Noon, Noon.AddDays(1)], (await HeldAsync()).Select(line => line.WrittenAt));
    }

    [Fact(DisplayName = "FR-001: lines written again after a write that failed are written whole")]
    public async Task LinesWrittenAgainAfterAFailedWriteAreWrittenWhole()
    {
        await ClearAsync();
        LogLine line = Line(Noon);

        await using (AsyncServiceScope failing = container.CreateAsyncScope())
        {
            await RunAsync(failing, $"ALTER TABLE {LogLineConfiguration.TableName} ADD CONSTRAINT ck_made_up_refusal CHECK (false) NOT VALID");

            try
            {
                await Assert.ThrowsAsync<DbUpdateException>(() => Lines(failing).AddAsync([line], Cancel));
            }
            finally
            {
                await RunAsync(failing, $"ALTER TABLE {LogLineConfiguration.TableName} DROP CONSTRAINT ck_made_up_refusal");
            }
        }

        await AddAsync(line);

        Assert.Equal(["A made-up line."], (await HeldAsync()).Select(held => held.Message));
    }

    [Fact(DisplayName = "FR-004: lines come newest first, older than a line, or the nearest newer than a line, newest first")]
    public async Task LinesComeNewestFirst()
    {
        await ClearAsync();
        await AddAsync([.. Enumerable.Range(1, 6).Select(second => Said($"line {second}", at: Noon.AddSeconds(second)))]);
        long[] ids = [.. (await HeldAsync()).Select(line => line.Id)];

        Assert.Equal(ids[3..].Reverse(), await IdsAsync(LogLineSelection.Everything, null, null, 3));
        Assert.Equal(ids[..2].Reverse(), await IdsAsync(LogLineSelection.Everything, ids[2], null, 3));
        Assert.Equal(ids[2..4].Reverse(), await IdsAsync(LogLineSelection.Everything, null, ids[1], 2));
        Assert.Equal(ids[2..4].Reverse(), await IdsAsync(LogLineSelection.Everything, ids[4], ids[1], 5));
    }

    [Fact(DisplayName = "FR-004: lines come by the time they were written, a line stored late under its own time, and lines of the same moment by their ids")]
    public async Task LinesComeByTheTimeTheyWereWritten()
    {
        await ClearAsync();
        await AddAsync(
            Said("api at 1", at: Noon.AddSeconds(1)),
            Said("api at 4", at: Noon.AddSeconds(4)),
            Said("driver at 3", LogSource.Driver, at: Noon.AddSeconds(3)),
            Said("driver also at 3", LogSource.Driver, at: Noon.AddSeconds(3)),
            Said("api at 5", at: Noon.AddSeconds(5)));

        Assert.Equal(
            ["api at 5", "api at 4", "driver also at 3", "driver at 3", "api at 1"],
            await MessagesAsync(LogLineSelection.Everything));
    }

    [Fact(DisplayName = "FR-004: lines before one are older than it by time, then by id at the same moment, whatever their ids")]
    public async Task LinesBeforeOneAreOlderThanItByTime()
    {
        await ClearAsync();
        await AddAsync(
            Said("api at 1", at: Noon.AddSeconds(1)),
            Said("api at 3", at: Noon.AddSeconds(3)),
            Said("api at 5", at: Noon.AddSeconds(5)),
            Said("driver at 2", LogSource.Driver, at: Noon.AddSeconds(2)),
            Said("driver at 3", LogSource.Driver, at: Noon.AddSeconds(3)),
            Said("driver at 4", LogSource.Driver, at: Noon.AddSeconds(4)));
        long[] ids = [.. (await HeldAsync()).Select(line => line.Id)];

        Assert.Equal([ids[1], ids[3], ids[0]], await IdsAsync(LogLineSelection.Everything, ids[4], null, 5));
        Assert.Equal([ids[0]], await IdsAsync(LogLineSelection.Everything, ids[3], null, 5));
        Assert.Equal([ids[3]], await IdsAsync(new LogLineSelection { Source = LogSource.Driver }, ids[4], null, 5));
        Assert.Equal([ids[3]], await IdsAsync(LogLineSelection.Everything, ids[4], ids[2], 5));
    }

    [Fact(DisplayName = "FR-004: a line that is no longer held leaves nothing before it")]
    public async Task ALineNoLongerHeldLeavesNothingBeforeIt()
    {
        await ClearAsync();
        await AddAsync([.. Enumerable.Range(1, 3).Select(second => Said($"line {second}", at: Noon.AddSeconds(second)))]);
        long[] ids = [.. (await HeldAsync()).Select(line => line.Id)];
        await using AsyncServiceScope forgetting = container.CreateAsyncScope();
        await RunAsync(forgetting, $"DELETE FROM {LogLineConfiguration.TableName} WHERE id = {ids[1]}");

        Assert.Empty(await IdsAsync(LogLineSelection.Everything, ids[1], null, 5));
        Assert.Empty(await IdsAsync(LogLineSelection.Everything, ids[2] + 1, null, 5));
    }

    [Fact(DisplayName = "FR-004: lines stored after one are the nearest stored after it, put in the order of their times")]
    public async Task LinesStoredAfterOneComeInTheOrderOfTheirTimes()
    {
        await ClearAsync();
        await AddAsync(
            Said("api at 10", at: Noon.AddSeconds(10)),
            Said("api at 12", at: Noon.AddSeconds(12)),
            Said("driver at 11", LogSource.Driver, at: Noon.AddSeconds(11)),
            Said("driver also at 11", LogSource.Driver, at: Noon.AddSeconds(11)),
            Said("driver at 9", LogSource.Driver, at: Noon.AddSeconds(9)),
            Said("api at 8", at: Noon.AddSeconds(8)));
        long[] ids = [.. (await HeldAsync()).Select(line => line.Id)];

        Assert.Equal([ids[1], ids[3], ids[2], ids[4]], await IdsAsync(LogLineSelection.Everything, null, ids[0], 4));
        Assert.Equal([ids[1], ids[3], ids[2], ids[4], ids[5]], await IdsAsync(LogLineSelection.Everything, null, ids[0], 9));
    }

    [Fact(DisplayName = "FR-004: lines are chosen by their service and by any of the levels named")]
    public async Task LinesAreChosenByServiceAndLevels()
    {
        await ClearAsync();
        await AddAsync(
            Said("api information"),
            Said("driver warning", LogSource.Driver, LogLevel.Warning),
            Said("api error", level: LogLevel.Error),
            Said("driver critical", LogSource.Driver, LogLevel.Critical));

        Assert.Equal(
            ["driver critical", "driver warning"],
            await MessagesAsync(new LogLineSelection { Source = LogSource.Driver }));
        Assert.Equal(
            ["driver critical", "api error"],
            await MessagesAsync(new LogLineSelection { Levels = [LogLevel.Error, LogLevel.Critical] }));
        Assert.Equal(
            ["driver warning"],
            await MessagesAsync(new LogLineSelection { Source = LogSource.Driver, Levels = [LogLevel.Information, LogLevel.Warning] }));
    }

    [Fact(DisplayName = "FR-004: text is found in the message or the category, whatever its case")]
    public async Task TextIsFoundInTheMessageOrTheCategory()
    {
        await ClearAsync();
        await AddAsync(
            Said("The Tuner was lost."),
            Said("Nothing here.", category: "Made.Up.Tuners"),
            Said("Nothing at all."));

        Assert.Equal(["Nothing here.", "The Tuner was lost."], await MessagesAsync(new LogLineSelection { Text = "tuner" }));
    }

    [Fact(DisplayName = "FR-004: percent signs, underscores and backslashes in the text are matched as written")]
    public async Task WildcardsInTheTextAreMatchedAsWritten()
    {
        await ClearAsync();
        await AddAsync(
            Said("100% done"),
            Said("1000 done"),
            Said("made_up"),
            Said("madeXup"),
            Said(@"a\b"),
            Said("ab"));

        Assert.Equal(["100% done"], await MessagesAsync(new LogLineSelection { Text = "0%" }));
        Assert.Equal(["made_up"], await MessagesAsync(new LogLineSelection { Text = "e_u" }));
        Assert.Equal([@"a\b"], await MessagesAsync(new LogLineSelection { Text = @"a\b" }));
    }

    [Fact(DisplayName = "FR-004: lines are chosen by a period, by any of the windows of a recording, and up to a line")]
    public async Task LinesAreChosenByTimes()
    {
        await ClearAsync();
        await AddAsync([.. Enumerable.Range(1, 9).Select(second => Said($"at {second}", at: Noon.AddSeconds(second)))]);
        long[] ids = [.. (await HeldAsync()).Select(line => line.Id)];

        Assert.Equal(["at 5", "at 4", "at 3"], await MessagesAsync(new LogLineSelection { From = Noon.AddSeconds(3), To = Noon.AddSeconds(5) }));
        Assert.Equal(
            ["at 8", "at 7", "at 3", "at 2"],
            await MessagesAsync(new LogLineSelection
            {
                Within = [new LogWindow(Noon.AddSeconds(2), Noon.AddSeconds(3)), new LogWindow(Noon.AddSeconds(7), Noon.AddSeconds(8))],
            }));
        Assert.Equal(["at 7", "at 3"], await MessagesAsync(new LogLineSelection
        {
            From = Noon.AddSeconds(3),
            To = Noon.AddSeconds(7),
            Within = [new LogWindow(Noon.AddSeconds(2), Noon.AddSeconds(3)), new LogWindow(Noon.AddSeconds(7), Noon.AddSeconds(8))],
        }));
        Assert.Empty(await MessagesAsync(new LogLineSelection { Within = [] }));
        Assert.Equal(["at 2", "at 1"], await MessagesAsync(new LogLineSelection { UpTo = ids[1] }));
    }

    [Fact(DisplayName = "FR-004: lines are chosen by any window of a recording or by naming any subject given, and the other choices still narrow them")]
    public async Task LinesAreChosenByWindowsOrByNaming()
    {
        const string Other = "00000000000000000000000000000001";
        await ClearAsync();
        await AddAsync(
            Said("names the recording", at: Noon.AddSeconds(1), subjects: [new LogSubject(LogSubjectKind.Recording, Recording)]),
            Said("names nothing", at: Noon.AddSeconds(2)),
            Said("names the job and another", at: Noon.AddSeconds(3), subjects: [new LogSubject(LogSubjectKind.Reservation, Other), new LogSubject(LogSubjectKind.EncodeJob, Job)]),
            Said("names another recording", at: Noon.AddSeconds(5), subjects: [new LogSubject(LogSubjectKind.Recording, Other)]),
            Said("within", LogSource.Driver, at: Noon.AddSeconds(7)),
            Said("names the job but is a warning", level: LogLevel.Warning, at: Noon.AddSeconds(8), subjects: [new LogSubject(LogSubjectKind.EncodeJob, Job)]));
        LogLineSelection chosen = new()
        {
            Levels = [LogLevel.Information],
            Within = [new LogWindow(Noon.AddSeconds(6), Noon.AddSeconds(7))],
            Naming = [new LogSubject(LogSubjectKind.Recording, Recording), new LogSubject(LogSubjectKind.EncodeJob, Job)],
        };

        await using AsyncServiceScope reading = container.CreateAsyncScope();
        LogLineMeasure measured = await Lines(reading).MeasureAsync(chosen, Cancel);

        Assert.Equal(["within", "names the job and another", "names the recording"], await MessagesAsync(chosen));
        Assert.Equal(["within", "names the job and another"], await MessagesAsync(chosen with { From = Noon.AddSeconds(2) }));
        Assert.Equal(["names the recording"], await MessagesAsync(chosen with { Within = [], Naming = [new LogSubject(LogSubjectKind.Recording, Recording)] }));
        Assert.Empty(await MessagesAsync(chosen with { Within = [], Naming = [] }));
        Assert.Equal((3L, Noon.AddSeconds(1), Noon.AddSeconds(7)), (measured.Lines, measured.Earliest, measured.Latest));
    }

    [Fact(DisplayName = "FR-008: an export reads the lines chosen oldest first by the time they were said, then in the order they were written")]
    public async Task AnExportReadsTheLinesOldestFirst()
    {
        await ClearAsync();
        await AddAsync(
            Said("api, third", at: Noon.AddSeconds(3)),
            Said("driver, first", LogSource.Driver, at: Noon.AddSeconds(1)),
            Said("api, second", at: Noon.AddSeconds(2)),
            Said("driver, also second", LogSource.Driver, at: Noon.AddSeconds(2)),
            Said("not chosen", level: LogLevel.Warning, at: Noon));

        await using AsyncServiceScope reading = container.CreateAsyncScope();
        List<string> read = [];

        await foreach (LogLine line in Lines(reading).ReadOldestFirstAsync(new LogLineSelection { Levels = [LogLevel.Information] }, Cancel))
        {
            read.Add(line.Message);
        }

        Assert.Equal(["driver, first", "api, second", "driver, also second", "api, third"], read);
    }

    [Fact(DisplayName = "FR-010: the lines chosen are measured as their count, the UTF-8 bytes of their category, message and exception with the indent of each line after the first, the last of them, and when the first and the last were written")]
    public async Task TheLinesChosenAreMeasured()
    {
        await ClearAsync();
        await AddAsync(
            LogLine.Write(Noon, LogSource.Api, LogLevel.Warning, "Made.Up", "Écrit.\nAgain.", "System.Exception: x\r\n   at Made.Up()", []),
            Said("not chosen"),
            LogLine.Write(Noon.AddSeconds(4), LogSource.Driver, LogLevel.Warning, "Made.Up", "line", null, []));
        long last = (await HeldAsync())[^1].Id;

        await using AsyncServiceScope reading = container.CreateAsyncScope();

        Assert.Equal(
            new LogLineMeasure(2, 7 + 14 + 36 + 7 + 4 + 4 + 4 + 4 + 1, last, Noon, Noon.AddSeconds(4)),
            await Lines(reading).MeasureAsync(new LogLineSelection { Levels = [LogLevel.Warning] }, Cancel));
        Assert.Equal(LogLineMeasure.None, await Lines(reading).MeasureAsync(new LogLineSelection { Levels = [LogLevel.Critical] }, Cancel));
    }

    [Fact(DisplayName = "FR-010: every kind of line break is measured for the indent it is written with, as the lines are counted in memory")]
    public async Task EveryKindOfLineBreakIsMeasured()
    {
        await ClearAsync();
        LogLine broken = LogLine.Write(Noon, LogSource.Api, LogLevel.Critical, "Made.Up", "A\rB\u2028C\u2029D\u0085E\fF\r\nG", "X\u2028Y", []);
        await AddAsync(broken);

        await using AsyncServiceScope reading = container.CreateAsyncScope();
        LogLineMeasure measured = await Lines(reading).MeasureAsync(new LogLineSelection { Levels = [LogLevel.Critical] }, Cancel);

        Assert.Equal(
            System.Text.Encoding.UTF8.GetByteCount(broken.Category + broken.Message + broken.Exception) + LogExportSize.IndentsOf(broken.Message, broken.Exception),
            measured.Bytes);
    }

    [Fact(DisplayName = "S-4: the subjects the lines chosen name are each read once")]
    public async Task TheSubjectsTheLinesChosenNameAreReadOnce()
    {
        await ClearAsync();
        await AddAsync(
            Said("names the recording", subjects: [new LogSubject(LogSubjectKind.Recording, Recording)]),
            Said("names both", subjects: [new LogSubject(LogSubjectKind.Recording, Recording), new LogSubject(LogSubjectKind.EncodeJob, Job)]),
            Said("names the recording again", subjects: [new LogSubject(LogSubjectKind.Recording, Recording)]),
            Said("not chosen", level: LogLevel.Warning, subjects: [new LogSubject(LogSubjectKind.Reservation, Job)]),
            Said("names nothing"));

        await using AsyncServiceScope reading = container.CreateAsyncScope();
        IReadOnlyList<LogSubject> named = await Lines(reading).SubjectsAsync(new LogLineSelection { Levels = [LogLevel.Information] }, Cancel);

        Assert.Equal(
            [new LogSubject(LogSubjectKind.EncodeJob, Job), new LogSubject(LogSubjectKind.Recording, Recording)],
            named.OrderBy(subject => subject.Kind.ToString(), StringComparer.Ordinal));
    }

    [Fact(DisplayName = "FR-006: errors count the critical lines too, and only lines written since the moment are counted")]
    public async Task ErrorsCountTheCriticalLinesToo()
    {
        await ClearAsync();
        await AddAsync(
            Said("before", level: LogLevel.Error, at: Noon.AddTicks(-1)),
            Said("error", level: LogLevel.Error, at: Noon),
            Said("critical", LogSource.Driver, LogLevel.Critical, at: Noon.AddHours(1)),
            Said("warning", LogSource.Driver, LogLevel.Warning, at: Noon.AddHours(2)),
            Said("information", at: Noon.AddHours(3)));

        await using AsyncServiceScope reading = container.CreateAsyncScope();

        Assert.Equal(new LogLineTally(2, 1), await Lines(reading).TallySinceAsync(Noon, Cancel));
    }

    private static LogLine Line(DateTime at)
        => LogLine.Write(at, LogSource.Api, LogLevel.Information, "Carina.Made.Up.Category", "A made-up line.", null, []);

    private static LogLine Said(
        string message,
        LogSource source = LogSource.Api,
        LogLevel level = LogLevel.Information,
        string category = "Carina.Made.Up.Category",
        DateTime? at = null,
        IReadOnlyList<LogSubject>? subjects = null)
        => LogLine.Write(at ?? Noon, source, level, category, message, null, subjects ?? []);

    private async Task<long[]> IdsAsync(LogLineSelection selection, long? before, long? after, int take)
    {
        await using AsyncServiceScope reading = container.CreateAsyncScope();

        return [.. (await Lines(reading).ListAsync(selection, before, after, take, Cancel)).Select(line => line.Id)];
    }

    private async Task<string[]> MessagesAsync(LogLineSelection selection)
    {
        await using AsyncServiceScope reading = container.CreateAsyncScope();

        return [.. (await Lines(reading).ListAsync(selection, null, null, 50, Cancel)).Select(line => line.Message)];
    }

    private static ILogLineRepository Lines(AsyncServiceScope scope)
        => scope.ServiceProvider.GetRequiredService<ILogLineRepository>();

    private static CarinaDbContext Context(AsyncServiceScope scope)
        => scope.ServiceProvider.GetRequiredService<CarinaDbContext>();

    private static async Task RunAsync(AsyncServiceScope scope, string sql)
        => await Context(scope).Database.ExecuteSqlRawAsync(sql, Cancel);

    private async Task AddAsync(params LogLine[] lines)
    {
        await using AsyncServiceScope writing = container.CreateAsyncScope();
        await Lines(writing).AddAsync(lines, Cancel);
    }

    private async Task<IReadOnlyList<LogLine>> HeldAsync()
    {
        await using AsyncServiceScope reading = container.CreateAsyncScope();

        return await Context(reading).Set<LogLine>().AsNoTracking().OrderBy(line => line.Id).ToListAsync(Cancel);
    }

    private async Task<string> ScalarAsync(string sql)
    {
        await using NpgsqlConnection connection = await database.OpenAsync();
        await using NpgsqlCommand reading = new(sql, connection);

        return Convert.ToString(await reading.ExecuteScalarAsync(Cancel), System.Globalization.CultureInfo.InvariantCulture)!;
    }

    private async Task ClearAsync()
    {
        await using AsyncServiceScope clearing = container.CreateAsyncScope();
        await Context(clearing).Set<LogLine>().ExecuteDeleteAsync(Cancel);
    }
}
