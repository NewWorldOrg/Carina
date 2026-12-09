using Carina.Domain.Driver;
using Carina.Domain.DriverStatus;
using Carina.Domain.Logs;
using Carina.Infrastructure.Persistence;
using Carina.TestSupport;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Puppis.Contracts;

namespace Carina.Infrastructure.Tests.DbIntegration.Domain.Logs;

[Trait("Category", "DbIntegration")]
public sealed class DriverLogDomainServiceTests(MigratedRepositoryDatabase database)
    : IClassFixture<MigratedRepositoryDatabase>
{
    private static readonly DateTimeOffset Noon = new(2031, 3, 4, 12, 0, 0, TimeSpan.Zero);

    private static readonly CancellationToken Cancel = CancellationToken.None;

    private readonly HeldDriverObservation status = new()
    {
        Current = DriverObservation.Of(new DriverHello(DriverProtocol.Version, "boot-a", [DriverCapabilities.Logs]), []),
    };

    private readonly ScriptedDriverClient driver = new();

    [Fact(DisplayName = "FR-002: the driver's lines are kept with where they were read up to, and an application started again reads on from there")]
    public async Task AnApplicationStartedAgainReadsOnFromWhereTheLinesWereReadUpTo()
    {
        await ClearAsync();
        driver.LogsAnswer = (after, _) => Answer(after + 1, after + 2);

        await using (ServiceProvider first = Container())
        {
            await ReadAsync(first);
        }

        await using ServiceProvider second = Container();
        await ReadAsync(second);

        Assert.Equal([0L, 2L], driver.LogAsks.Select(ask => ask.After));
        Assert.Equal(
            [
                (LogSource.Driver, LogLevel.Warning, "line 1", Noon.AddSeconds(1).UtcDateTime),
                (LogSource.Driver, LogLevel.Warning, "line 2", Noon.AddSeconds(2).UtcDateTime),
                (LogSource.Driver, LogLevel.Warning, "line 3", Noon.AddSeconds(3).UtcDateTime),
                (LogSource.Driver, LogLevel.Warning, "line 4", Noon.AddSeconds(4).UtcDateTime),
            ],
            await HeldAsync(second));
        Assert.Equal(new DriverLogPosition("boot-a", 4), await PositionAsync(second));
    }

    [Fact(DisplayName = "FR-002: the warning that counts the lines let go is kept as the API's, before the line read after them")]
    public async Task TheWarningThatCountsTheLinesLetGoIsKeptBeforeTheLineAfterThem()
    {
        await ClearAsync();
        driver.LogsAnswer = (after, _) => after is 0 ? Answer(1) : Answer(8, 9);

        await using ServiceProvider container = Container();
        await ReadAsync(container);
        await ReadAsync(container);

        Assert.Equal(
            [
                (LogSource.Driver, LogLevel.Warning, "line 1", Noon.AddSeconds(1).UtcDateTime),
                (LogSource.Api, LogLevel.Warning, $"6 {DriverLogDomainService.MissedLines}", Noon.AddSeconds(8).UtcDateTime),
                (LogSource.Driver, LogLevel.Warning, "line 8", Noon.AddSeconds(8).UtcDateTime),
                (LogSource.Driver, LogLevel.Warning, "line 9", Noon.AddSeconds(9).UtcDateTime),
            ],
            await HeldAsync(container));
    }

    [Fact(DisplayName = "FR-002: where an earlier boot of the driver was read up to is kept, and an application started again reads that boot on from there before the current boot")]
    public async Task AnApplicationStartedAgainReadsAnEarlierBootOnFromWhereItWasReadUpTo()
    {
        await ClearAsync();
        status.Current = DriverObservation.Of(
            new DriverHello(DriverProtocol.Version, "boot-c", [DriverCapabilities.Logs, DriverCapabilities.PreviousBootLogs]),
            []);
        driver.LogsAnswer = (_, _) => DriverCall<DriverLogsDto>.Reached(new DriverLogsDto { BootId = "boot-c", PreviousBoots = ["boot-a"] });
        driver.BootLogsAnswer = (boot, after, _) => (boot, after) switch
        {
            ("boot-a", 0) => Answer(boot, 1, 2),
            ("boot-a", 2) => DriverCall<DriverLogsDto>.Unreachable("made up"),
            _ => Answer(boot),
        };

        await using (ServiceProvider first = Container())
        {
            await ReadAsync(first);
            Assert.Equal(new DriverLogPosition("boot-a", 2), await EarlierPositionAsync(first));
        }

        driver.BootLogsAnswer = (boot, after, _) => (boot, after) switch
        {
            ("boot-a", 2) => Answer(boot, 3),
            ("boot-c", 0) => Answer(boot, 1),
            _ => Answer(boot),
        };

        await using ServiceProvider second = Container();
        await ReadAsync(second);

        Assert.Equal(
            [("boot-a", 0L), ("boot-a", 2L), ("boot-c", 0L), ("boot-a", 2L), ("boot-a", 3L), ("boot-c", 0L)],
            driver.BootLogAsks.Select(ask => (ask.BootId, ask.After)));
        Assert.Equal(["line 1", "line 2", "line 3", "line 1"], (await HeldAsync(second)).Select(line => line.Item3));
        Assert.Equal(new DriverLogPosition("boot-c", 1), await PositionAsync(second));
    }

    private ServiceProvider Container()
        => database.Infrastructure(services =>
        {
            services.AddSingleton<IDriverStatusReader>(status);
            services.AddSingleton<IDriverClient>(driver);
        });

    private static async Task ReadAsync(ServiceProvider container)
    {
        await using AsyncServiceScope scope = container.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<DriverLogDomainService>().ReadAsync(Cancel);
    }

    private static async Task<IReadOnlyList<(LogSource, LogLevel, string, DateTime)>> HeldAsync(ServiceProvider container)
    {
        await using AsyncServiceScope scope = container.CreateAsyncScope();
        List<LogLine> held = await scope.ServiceProvider.GetRequiredService<CarinaDbContext>()
            .Set<LogLine>()
            .OrderBy(line => line.Id)
            .ToListAsync(Cancel);

        return [.. held.Select(line => (line.Source, line.Level, line.Message, line.WrittenAt))];
    }

    private static async Task<DriverLogPosition> EarlierPositionAsync(ServiceProvider container)
    {
        await using AsyncServiceScope scope = container.CreateAsyncScope();

        return LogSettings.DriverEarlierPositionOver(
            await scope.ServiceProvider.GetRequiredService<ILogSettingsRepository>().ReadAsync(Cancel));
    }

    private static async Task<DriverLogPosition> PositionAsync(ServiceProvider container)
    {
        await using AsyncServiceScope scope = container.CreateAsyncScope();

        return LogSettings.DriverPositionOver(
            await scope.ServiceProvider.GetRequiredService<ILogSettingsRepository>().ReadAsync(Cancel));
    }

    private static DriverCall<DriverLogsDto> Answer(params long[] seqs) => Answer("boot-a", seqs);

    private static DriverCall<DriverLogsDto> Answer(string bootId, params long[] seqs)
        => DriverCall<DriverLogsDto>.Reached(new DriverLogsDto
        {
            BootId = bootId,
            Lines =
            [
                .. seqs.Select(seq => new DriverLogLineDto
                {
                    Seq = seq,
                    At = Noon.AddSeconds(seq),
                    Level = DriverLogLevel.Warning,
                    Category = "Made.Up.Tuning",
                    Message = $"line {seq}",
                }),
            ],
        });

    private async Task ClearAsync()
    {
        await using ServiceProvider container = database.Infrastructure();
        await using AsyncServiceScope scope = container.CreateAsyncScope();
        CarinaDbContext context = scope.ServiceProvider.GetRequiredService<CarinaDbContext>();
        await context.Set<LogLine>().ExecuteDeleteAsync(Cancel);
        await context.Set<LogSettings>().ExecuteDeleteAsync(Cancel);
    }
}
