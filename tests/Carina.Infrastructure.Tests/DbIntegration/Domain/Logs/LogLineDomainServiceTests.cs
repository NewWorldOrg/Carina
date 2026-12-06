using System.Diagnostics;

using Carina.Domain.Logs;
using Carina.Domain.Recordings;
using Carina.Infrastructure.Persistence;
using Carina.Infrastructure.Persistence.Configurations;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Npgsql;

using Xunit.Abstractions;

namespace Carina.Infrastructure.Tests.DbIntegration.Domain.Logs;

[Trait("Category", "DbIntegration")]
public sealed class LogLineDomainServiceTests(MigratedRepositoryDatabase database, ITestOutputHelper output)
    : IClassFixture<MigratedRepositoryDatabase>, IAsyncLifetime
{
    private const int Rows = 100_000;

    private const int MeasuredRuns = 3;

    private const string Named = "0123456789abcdef0123456789abcdef";

    private static readonly TimeSpan Budget = TimeSpan.FromMilliseconds(200);

    private static readonly CancellationToken Cancel = CancellationToken.None;

    private readonly RecordedCommands recorded = new();

    private ServiceProvider container = null!;

    public async Task InitializeAsync()
    {
        container = database.Infrastructure(replace =>
            replace.ConfigureDbContext<CarinaDbContext>(options => options.AddInterceptors(recorded)));
        await FilledAsync();
    }

    public async Task DisposeAsync() => await container.DisposeAsync();

    [Fact(DisplayName = "FR-004: the newest 50 of 100,000 lines are read down the newest-first index without sorting the table")]
    public async Task TheNewestFiftyAreReadDownTheIndex()
    {
        LogLinePage page = await MeasuredAsync(new LogLineFilter(), nameof(TheNewestFiftyAreReadDownTheIndex));

        Assert.Equal(50, page.Lines.Count);
        Assert.True(page.More);
        Assert.Equal(Enumerable.Range(Rows - 49, 50).Reverse().Select(seq => (long)seq), page.Lines.Select(line => line.Line.Id));

        QueryPlan plan = await PlanOfTheListAsync();
        Assert.Contains(plan.NodeTypes, node => node is "Index Scan" or "Index Only Scan");
        Assert.DoesNotContain("Seq Scan", plan.NodeTypes);
        Assert.DoesNotContain("Sort", plan.NodeTypes);
    }

    [Theory(DisplayName = "FR-004: 50 lines chosen from 100,000 come back within 200 ms")]
    [InlineData("errors")]
    [InlineData("driver warnings")]
    [InlineData("text")]
    [InlineData("text found nowhere")]
    [InlineData("recording")]
    [InlineData("older page")]
    public async Task FiftyLinesChosenFromAHundredThousandComeBackInTime(string shape)
    {
        (LogLineFilter filter, long? before) = shape switch
        {
            "errors" => (new LogLineFilter { Levels = [LogLevelChoice.Error] }, (long?)null),
            "driver warnings" => (new LogLineFilter { Source = LogSource.Driver, Levels = [LogLevelChoice.Warning] }, null),
            "text" => (new LogLineFilter { Text = "NEEDLE" }, null),
            "text found nowhere" => (new LogLineFilter { Text = "found nowhere" }, null),
            "recording" => (new LogLineFilter { Recording = new RecordingId(Guid.ParseExact(Named, "N")) }, null),
            _ => (new LogLineFilter(), Rows / 2),
        };

        LogLinePage page = await MeasuredAsync(filter, shape, before);

        Assert.Equal(shape is "text found nowhere" ? 0 : 50, page.Lines.Count);
    }

    private async Task<LogLinePage> MeasuredAsync(LogLineFilter filter, string shape, long? before = null)
    {
        LogLineAsk ask = LogLineAsk.For(filter, before, null, null)!;
        LogLinePage page = await ListAsync(ask);
        List<TimeSpan> runs = [];

        for (int run = 0; run < MeasuredRuns; run++)
        {
            long started = Stopwatch.GetTimestamp();
            page = await ListAsync(ask);
            runs.Add(Stopwatch.GetElapsedTime(started));
        }

        output.WriteLine($"{shape}: {string.Join(", ", runs.Select(took => $"{took.TotalMilliseconds:F1} ms"))}");
        Assert.All(runs, took => Assert.True(
            took < Budget,
            $"{shape} answered in {took.TotalMilliseconds:F1} ms, over the {Budget.TotalMilliseconds:F0} ms budget."));

        return page;
    }

    private async Task<LogLinePage> ListAsync(LogLineAsk ask)
    {
        await using AsyncServiceScope reading = container.CreateAsyncScope();

        return await reading.ServiceProvider.GetRequiredService<LogLineDomainService>().ListAsync(ask, Cancel);
    }

    private async Task<QueryPlan> PlanOfTheListAsync()
    {
        RecordedCommand listing = recorded.Seen.Last(command =>
            command.Text.Contains(LogLineConfiguration.TableName, StringComparison.Ordinal)
            && command.Text.Contains("LIMIT", StringComparison.Ordinal));
        QueryPlan plan = await RecordedCommands.PlanForAsync(database.ConnectionString, listing, Cancel);
        output.WriteLine(listing.Text);
        output.WriteLine(string.Join(" / ", plan.NodeTypes));

        return plan;
    }

    private async Task FilledAsync()
    {
        await using NpgsqlConnection connection = await database.OpenAsync();
        await using NpgsqlCommand counting = new($"SELECT count(*) FROM {LogLineConfiguration.TableName}", connection);

        if (Convert.ToInt64(await counting.ExecuteScalarAsync(Cancel), System.Globalization.CultureInfo.InvariantCulture) is Rows)
        {
            return;
        }

        await using NpgsqlCommand filling = new(
            $$"""
            TRUNCATE {{LogLineConfiguration.TableName}} RESTART IDENTITY;
            INSERT INTO {{LogLineConfiguration.TableName}} (written_at, source, level, category, message, exception, subjects)
            SELECT timestamptz '2031-03-04 00:00:00+00' + seq * interval '1 second',
                   CASE WHEN seq % 2 = 0 THEN 'Api' ELSE 'Driver' END,
                   CASE WHEN seq % 100 = 0 THEN 'Critical' WHEN seq % 25 = 0 THEN 'Error' WHEN seq % 7 = 0 THEN 'Warning' ELSE 'Information' END,
                   'Made.Up.Category' || (seq % 40),
                   'A made-up line ' || seq || '.' || CASE WHEN seq % 500 = 0 THEN ' The needle.' ELSE '' END,
                   CASE WHEN seq % 25 = 0 THEN 'System.InvalidOperationException: A made-up failure.' END,
                   CASE WHEN seq % 100 = 1 THEN jsonb_build_array(jsonb_build_object(
                       'kind', 'recording',
                       'id', CASE WHEN seq % 1000 = 1 THEN '{{Named}}' ELSE md5(seq::text) END)) END
            FROM generate_series(1, {{Rows}}) AS seq;
            ANALYZE {{LogLineConfiguration.TableName}};
            """,
            connection);
        await filling.ExecuteNonQueryAsync(Cancel);
    }
}
