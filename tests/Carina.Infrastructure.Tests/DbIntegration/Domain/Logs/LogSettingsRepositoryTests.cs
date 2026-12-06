using Carina.Domain.Logs;
using Carina.Infrastructure.Persistence;
using Carina.Infrastructure.Persistence.Configurations;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Npgsql;

namespace Carina.Infrastructure.Tests.DbIntegration.Domain.Logs;

[Trait("Category", "DbIntegration")]
public sealed class LogSettingsRepositoryTests(MigratedRepositoryDatabase database)
    : IClassFixture<MigratedRepositoryDatabase>, IAsyncLifetime
{
    private static readonly CancellationToken Cancel = CancellationToken.None;

    private readonly ServiceProvider container = database.Infrastructure();

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync() => await container.DisposeAsync();

    [Fact(DisplayName = "FR-007: a database where nobody has chosen how long lines are kept holds no row, so they are kept without an end")]
    public async Task ADatabaseNobodyHasChangedHoldsNoRow()
    {
        await ClearAsync();

        Assert.Null(await ReadAsync());
    }

    [Fact(DisplayName = "FR-007: the days chosen are read back as written, without an end included, and writing them again keeps one row")]
    public async Task TheDaysChosenAreReadBackAndWritingAgainKeepsOneRow()
    {
        await ClearAsync();

        await SaveAsync(LogSettings.Set(30));
        LogSettings? first = await ReadAsync();
        await SaveAsync(LogSettings.Set(null));
        LogSettings? second = await ReadAsync();
        await SaveAsync(LogSettings.Set(365));
        LogSettings? third = await ReadAsync();

        Assert.Equal(((int?)30, (int?)null, (int?)365), (first!.RetentionDays, second!.RetentionDays, third!.RetentionDays));
        Assert.Equal(LogSettings.TheOnlyRow, third.Id);

        await using AsyncServiceScope counting = container.CreateAsyncScope();
        Assert.Equal(1, await counting.ServiceProvider.GetRequiredService<CarinaDbContext>().Set<LogSettings>().CountAsync(Cancel));
    }

    [Theory(DisplayName = "FR-007: the table itself refuses a second row and days that are not offered")]
    [InlineData("(2, NULL)", LogSettingsConfiguration.SingleRowCheck)]
    [InlineData("(1, 14)", LogSettingsConfiguration.RetentionCheck)]
    [InlineData("(1, 0)", LogSettingsConfiguration.RetentionCheck)]
    public async Task TheTableItselfRefusesWhatItCannotHold(string values, string check)
    {
        await ClearAsync();

        PostgresException refusal = await Assert.ThrowsAsync<PostgresException>(
            () => RunAsync($"INSERT INTO {LogSettingsConfiguration.TableName} (id, retention_days) VALUES {values}"));

        Assert.Equal((PostgresErrorCodes.CheckViolation, check), (refusal.SqlState, refusal.ConstraintName));
    }

    private async Task SaveAsync(LogSettings settings)
    {
        await using AsyncServiceScope writing = container.CreateAsyncScope();
        await writing.ServiceProvider.GetRequiredService<ILogSettingsRepository>().SaveAsync(settings, Cancel);
    }

    private async Task<LogSettings?> ReadAsync()
    {
        await using AsyncServiceScope reading = container.CreateAsyncScope();

        return await reading.ServiceProvider.GetRequiredService<ILogSettingsRepository>().ReadAsync(Cancel);
    }

    private async Task RunAsync(string sql)
    {
        await using AsyncServiceScope running = container.CreateAsyncScope();
        await running.ServiceProvider.GetRequiredService<CarinaDbContext>().Database.ExecuteSqlRawAsync(sql, Cancel);
    }

    private async Task ClearAsync()
    {
        await using AsyncServiceScope clearing = container.CreateAsyncScope();
        await clearing.ServiceProvider.GetRequiredService<CarinaDbContext>().Set<LogSettings>().ExecuteDeleteAsync(Cancel);
    }
}
