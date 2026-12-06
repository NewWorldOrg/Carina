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

    private static async Task<DriverLogPosition> PositionAsync(ServiceProvider container)
    {
        await using AsyncServiceScope scope = container.CreateAsyncScope();

        return LogSettings.DriverPositionOver(
            await scope.ServiceProvider.GetRequiredService<ILogSettingsRepository>().ReadAsync(Cancel));
    }

    private static DriverCall<DriverLogsDto> Answer(params long[] seqs)
        => DriverCall<DriverLogsDto>.Reached(new DriverLogsDto
        {
            BootId = "boot-a",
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
