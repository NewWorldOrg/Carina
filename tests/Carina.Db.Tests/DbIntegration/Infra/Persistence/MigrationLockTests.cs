using Carina.Infrastructure.Persistence;

using Microsoft.EntityFrameworkCore;

using Npgsql;

namespace Carina.Db.Tests.DbIntegration.Infra.Persistence;

[Collection(ConnectionEnvironmentCollection.Name)]
[Trait("Category", "DbIntegration")]
public sealed class MigrationLockTests
{
    private const string ScratchDatabase = "carina_migration_lock_test";

    private const string LostScratchDatabase = "carina_migration_lock_lost_test";

    private static string ScratchConnectionString()
    {
        string? configured = Environment.GetEnvironmentVariable(
            CarinaDbContextFactory.ConnectionStringVariable
        );

        if (string.IsNullOrWhiteSpace(configured))
        {
            throw new InvalidOperationException(
                $"DbIntegration tests need {CarinaDbContextFactory.ConnectionStringVariable} pointing at the compose db service."
            );
        }

        return new NpgsqlConnectionStringBuilder(configured)
        {
            Database = ScratchDatabase,
        }.ConnectionString;
    }

    private static async Task<NpgsqlConnection> HoldTheLock(string connectionString)
    {
        string unpooled = new NpgsqlConnectionStringBuilder(connectionString)
        {
            Pooling = false,
        }.ConnectionString;

        var holder = new NpgsqlConnection(unpooled);
        await holder.OpenAsync();

        await using NpgsqlCommand command = holder.CreateCommand();
        command.CommandText = $"SELECT pg_advisory_lock({MigrationLock.Key})";
        await command.ExecuteScalarAsync();

        return holder;
    }

    [Fact]
    public async Task ASecondMigrationWaitsForTheOneThatHoldsTheLock()
    {
        string connectionString = ScratchConnectionString();

        await using (CarinaDbContext setup = CarinaDbContextFactory.Create(connectionString))
        {
            await setup.Database.EnsureDeletedAsync();
            await setup.Database.MigrateAsync();
        }

        NpgsqlConnection holder = await HoldTheLock(connectionString);

        using var scope = new EnvironmentVariableScope(
            CarinaDbContextFactory.ConnectionStringVariable,
            connectionString
        );

        var error = new StringWriter();
        Task<int> blocked = Task.Run(() => DbEntryPoint.RunAsync(["--migrate"], error));

        Task finishedEarly = await Task.WhenAny(blocked, Task.Delay(TimeSpan.FromSeconds(3)));

        Assert.NotSame(blocked, finishedEarly);

        await holder.DisposeAsync();

        Assert.Equal(DbEntryPoint.SuccessExitCode, await blocked);
        Assert.Contains("holds the migration lock", error.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheLockIsReleasedSoTheNextMigrationRunsStraightAway()
    {
        string connectionString = ScratchConnectionString();

        using var scope = new EnvironmentVariableScope(
            CarinaDbContextFactory.ConnectionStringVariable,
            connectionString
        );

        Assert.Equal(
            DbEntryPoint.SuccessExitCode,
            await DbEntryPoint.RunAsync(["--migrate"], new StringWriter())
        );

        var error = new StringWriter();

        Assert.Equal(
            DbEntryPoint.SuccessExitCode,
            await DbEntryPoint.RunAsync(["--migrate"], error)
        );

        Assert.DoesNotContain("holds the migration lock", error.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task OnceTheLockIsLetGoAnotherConnectionTakesItStraightAway()
    {
        string connectionString = await ScratchThatIsThereAsync();

        await using (CarinaDbContext context = CarinaDbContextFactory.Create(connectionString))
        {
            await using MigrationLock lease = await MigrationLock.TakeAsync(context, new StringWriter());

            Assert.False(await TakenByAnotherAsync(connectionString));
        }

        Assert.True(await TakenByAnotherAsync(connectionString));
    }

    [Fact]
    public async Task LettingGoOfALockWhoseConnectionWasLostAndCannotBeOpenedAgainThrowsNothingOfItsOwn()
    {
        string connectionString = await EmptyScratchAsync(LostScratchDatabase);

        await using CarinaDbContext context = CarinaDbContextFactory.Create(connectionString);
        MigrationLock lease = await MigrationLock.TakeAsync(context, new StringWriter());
        int holder = await context.Database.SqlQueryRaw<int>("SELECT pg_backend_pid() AS \"Value\"").SingleAsync();

        try
        {
            await OnTheServerAsync(
                $"ALTER DATABASE {LostScratchDatabase} WITH ALLOW_CONNECTIONS false",
                $"SELECT pg_terminate_backend({holder})");
            await Assert.ThrowsAnyAsync<Exception>(() => context.Database.ExecuteSqlRawAsync("SELECT 1"));

            await lease.DisposeAsync();
        }
        finally
        {
            await OnTheServerAsync($"ALTER DATABASE {LostScratchDatabase} WITH ALLOW_CONNECTIONS true");
        }

        Assert.True(await TakenByAnotherAsync(connectionString));
    }

    [Fact]
    public async Task TheLockIsNotTakenOnAConnectionSomebodyElseOpened()
    {
        string connectionString = await ScratchThatIsThereAsync();

        await using CarinaDbContext context = CarinaDbContextFactory.Create(connectionString);
        await context.Database.OpenConnectionAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(() => MigrationLock.TakeAsync(context, new StringWriter()));
    }

    private static async Task<string> ScratchThatIsThereAsync()
    {
        string connectionString = ScratchConnectionString();

        await using CarinaDbContext setup = CarinaDbContextFactory.Create(connectionString);
        await setup.Database.MigrateAsync();

        return connectionString;
    }

    private static async Task<bool> TakenByAnotherAsync(string connectionString)
    {
        await using var another = new NpgsqlConnection(
            new NpgsqlConnectionStringBuilder(connectionString) { Pooling = false }.ConnectionString);
        await another.OpenAsync();

        await using NpgsqlCommand trying = another.CreateCommand();
        trying.CommandText = $"SELECT pg_try_advisory_lock({MigrationLock.Key})";

        return (bool)(await trying.ExecuteScalarAsync())!;
    }

    private static async Task<string> EmptyScratchAsync(string database)
    {
        await OnTheServerAsync($"DROP DATABASE IF EXISTS {database} WITH (FORCE)", $"CREATE DATABASE {database}");

        return new NpgsqlConnectionStringBuilder(ScratchConnectionString()) { Database = database }.ConnectionString;
    }

    private static async Task OnTheServerAsync(params string[] statements)
    {
        await using var server = new NpgsqlConnection(
            new NpgsqlConnectionStringBuilder(ScratchConnectionString()) { Database = "postgres", Pooling = false }
                .ConnectionString);
        await server.OpenAsync();

        foreach (string statement in statements)
        {
            await using NpgsqlCommand running = server.CreateCommand();
            running.CommandText = statement;
            await running.ExecuteNonQueryAsync();
        }
    }
}
