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

    [Fact(DisplayName = "FR-004: lines are chosen by any of the subjects they name")]
    public async Task LinesAreChosenByAnyOfTheSubjectsTheyName()
    {
        await ClearAsync();
        await AddAsync(
            Said("names the recording", subjects: [new LogSubject(LogSubjectKind.Recording, Recording)]),
            Said("names the job beside another", subjects: [new LogSubject(LogSubjectKind.Recording, Job), new LogSubject(LogSubjectKind.EncodeJob, Job)]),
            Said("names the recording as a job", subjects: [new LogSubject(LogSubjectKind.EncodeJob, Recording)]),
            Said("names nothing"));

        LogLineSelection naming = new()
        {
            NamingAny = [new LogSubject(LogSubjectKind.Recording, Recording), new LogSubject(LogSubjectKind.EncodeJob, Job)],
        };

        Assert.Equal(["names the job beside another", "names the recording"], await MessagesAsync(naming));
        Assert.Equal(2, await CountAsync(naming));
        Assert.Empty(await MessagesAsync(new LogLineSelection { NamingAny = [] }));
    }

    [Fact(DisplayName = "FR-008: the lines chosen are counted")]
    public async Task TheLinesChosenAreCounted()
    {
        await ClearAsync();
        await AddAsync(Said("one", level: LogLevel.Warning), Said("two"), Said("three", level: LogLevel.Warning));

        Assert.Equal(
            (3L, 2L),
            (await CountAsync(LogLineSelection.Everything), await CountAsync(new LogLineSelection { Levels = [LogLevel.Warning] })));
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

    private async Task<long> CountAsync(LogLineSelection selection)
    {
        await using AsyncServiceScope reading = container.CreateAsyncScope();

        return await Lines(reading).CountAsync(selection, Cancel);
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
