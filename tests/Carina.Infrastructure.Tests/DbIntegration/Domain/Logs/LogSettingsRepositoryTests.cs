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

    [Fact(DisplayName = "FR-002: the driver's boot and the line read up to are read back as written, and a row written by them alone keeps its lines without an end")]
    public async Task TheDriversBootAndLineAreReadBack()
    {
        await ClearAsync();

        await SaveDriverPositionAsync(new DriverLogPosition("boot-a", 41));
        LogSettings? first = await ReadAsync();
        await SaveDriverPositionAsync(new DriverLogPosition("boot-b", 0));
        LogSettings? second = await ReadAsync();

        Assert.Equal(
            (new DriverLogPosition("boot-a", 41), (int?)null, new DriverLogPosition("boot-b", 0)),
            (first!.DriverPosition, first.RetentionDays, second!.DriverPosition));
    }

    [Fact(DisplayName = "FR-002, FR-007: choosing the days kept leaves the driver's position, and keeping the position leaves the days")]
    public async Task TheDaysAndThePositionAreWrittenApart()
    {
        await ClearAsync();

        await SaveAsync(LogSettings.Set(30));
        await SaveDriverPositionAsync(new DriverLogPosition("boot-a", 41));
        LogSettings? afterThePosition = await ReadAsync();
        await SaveAsync(LogSettings.Set(90));
        LogSettings? afterTheDays = await ReadAsync();

        Assert.Equal(((int?)30, new DriverLogPosition("boot-a", 41)), (afterThePosition!.RetentionDays, afterThePosition.DriverPosition));
        Assert.Equal(((int?)90, new DriverLogPosition("boot-a", 41)), (afterTheDays!.RetentionDays, afterTheDays.DriverPosition));
    }

    [Fact(DisplayName = "FR-002: where an earlier boot was read up to is written apart from where the current boot was, and each leaves the other and the days")]
    public async Task WhereAnEarlierBootWasReadUpToIsWrittenApart()
    {
        await ClearAsync();

        await SaveAsync(LogSettings.Set(30));
        await SaveDriverPositionAsync(new DriverLogPosition("boot-c", 600));
        await SaveDriverEarlierPositionAsync(new DriverLogPosition("boot-a", 41));
        LogSettings? afterTheEarlier = await ReadAsync();
        await SaveDriverPositionAsync(new DriverLogPosition("boot-c", 610));
        LogSettings? afterTheCurrent = await ReadAsync();

        Assert.Equal(
            ((int?)30, new DriverLogPosition("boot-c", 600), new DriverLogPosition("boot-a", 41)),
            (afterTheEarlier!.RetentionDays, afterTheEarlier.DriverPosition, afterTheEarlier.DriverEarlierPosition));
        Assert.Equal(
            ((int?)30, new DriverLogPosition("boot-c", 610), new DriverLogPosition("boot-a", 41)),
            (afterTheCurrent!.RetentionDays, afterTheCurrent.DriverPosition, afterTheCurrent.DriverEarlierPosition));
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

    private async Task SaveDriverPositionAsync(DriverLogPosition position)
    {
        await using AsyncServiceScope writing = container.CreateAsyncScope();
        await writing.ServiceProvider.GetRequiredService<ILogSettingsRepository>().SaveDriverPositionAsync(position, Cancel);
    }

    private async Task SaveDriverEarlierPositionAsync(DriverLogPosition position)
    {
        await using AsyncServiceScope writing = container.CreateAsyncScope();
        await writing.ServiceProvider.GetRequiredService<ILogSettingsRepository>().SaveDriverEarlierPositionAsync(position, Cancel);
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
