using Carina.Domain.Logs;
using Carina.Infrastructure.Persistence;
using Carina.TestSupport;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Carina.Infrastructure.Tests.DbIntegration.Domain.Logs;

[Trait("Category", "DbIntegration")]
public sealed class LogRetentionDomainServiceTests(MigratedRepositoryDatabase database)
    : IClassFixture<MigratedRepositoryDatabase>, IAsyncLifetime
{
    private static readonly DateTime Noon = new(2031, 3, 4, 12, 0, 0, DateTimeKind.Utc);

    private static readonly CancellationToken Cancel = CancellationToken.None;

    private readonly HandTurnedClock clock = new(new DateTimeOffset(Noon));

    private ServiceProvider? container;

    private ServiceProvider Container => container ??= database.Infrastructure(services => services.AddSingleton<TimeProvider>(clock));

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        if (container is not null)
        {
            await container.DisposeAsync();
        }
    }

    [Fact(DisplayName = "FR-007: shortening how long lines are kept forgets the lines past it at once, and the next round forgets those that pass it later")]
    public async Task ShorteningForgetsAtOnceAndTheNextRoundForgetsLater()
    {
        await ClearAsync();
        await AddAsync(Line(Noon.AddDays(-40)), Line(Noon.AddDays(-29)), Line(Noon.AddDays(-1)));

        LogRetentionChange change = await AsOneCallerAsync(retention => retention.ChangeAsync(30, Cancel));

        Assert.Equal(((int?)30, 1), (change.Settings!.RetentionDays, change.Forgotten));
        Assert.Equal([Noon.AddDays(-29), Noon.AddDays(-1)], await HeldAsync());

        clock.Turn(TimeSpan.FromDays(2));

        Assert.Equal(1, await AsOneCallerAsync(retention => retention.ForgetExpiredAsync(Cancel)));
        Assert.Equal([Noon.AddDays(-1)], await HeldAsync());
    }

    [Fact(DisplayName = "FR-007: lines kept without an end are never forgotten")]
    public async Task LinesKeptWithoutAnEndAreNeverForgotten()
    {
        await ClearAsync();
        await AddAsync(Line(Noon.AddYears(-10)));

        LogRetentionChange change = await AsOneCallerAsync(retention => retention.ChangeAsync(null, Cancel));

        Assert.Equal(0, change.Forgotten);
        Assert.Equal(0, await AsOneCallerAsync(retention => retention.ForgetExpiredAsync(Cancel)));
        Assert.Single(await HeldAsync());
    }

    private static LogLine Line(DateTime at)
        => LogLine.Write(at, LogSource.Api, LogLevel.Information, "Carina.Made.Up.Category", "A made-up line.", null, []);

    private async Task<T> AsOneCallerAsync<T>(Func<LogRetentionDomainService, Task<T>> ask)
    {
        await using AsyncServiceScope scope = Container.CreateAsyncScope();

        return await ask(scope.ServiceProvider.GetRequiredService<LogRetentionDomainService>());
    }

    private async Task AddAsync(params LogLine[] lines)
    {
        await using AsyncServiceScope writing = Container.CreateAsyncScope();
        await writing.ServiceProvider.GetRequiredService<ILogLineRepository>().AddAsync(lines, Cancel);
    }

    private async Task<IReadOnlyList<DateTime>> HeldAsync()
    {
        await using AsyncServiceScope reading = Container.CreateAsyncScope();

        return await reading.ServiceProvider.GetRequiredService<CarinaDbContext>()
            .Set<LogLine>()
            .OrderBy(line => line.WrittenAt)
            .Select(line => line.WrittenAt)
            .ToListAsync(Cancel);
    }

    private async Task ClearAsync()
    {
        await using AsyncServiceScope clearing = Container.CreateAsyncScope();
        CarinaDbContext context = clearing.ServiceProvider.GetRequiredService<CarinaDbContext>();
        await context.Set<LogLine>().ExecuteDeleteAsync(Cancel);
        await context.Set<LogSettings>().ExecuteDeleteAsync(Cancel);
    }
}
