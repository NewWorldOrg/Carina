using Carina.Infrastructure.Persistence;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

using Npgsql;

namespace Carina.Db.Tests.DbIntegration.Infra.Persistence;

[Collection(ConnectionEnvironmentCollection.Name)]
[Trait("Category", "DbIntegration")]
public sealed class DbEntryPointTests
{
    [Fact]
    public async Task EntryPointMigratesRepeatablyAndFailsLoudlyOnBadCredentials()
    {
        string connectionString = MigrationScratch.ConnectionString();

        using (new EnvironmentVariableScope(CarinaDbContextFactory.ConnectionStringVariable, connectionString))
        {
            Assert.Equal(DbEntryPoint.SuccessExitCode, await DbEntryPoint.RunAsync(["--migrate"], new StringWriter()));
            Assert.Equal(DbEntryPoint.SuccessExitCode, await DbEntryPoint.RunAsync(["--migrate"], new StringWriter()));
        }

        string wrongPassword = new NpgsqlConnectionStringBuilder(connectionString) { Password = "wrong" }.ConnectionString;

        using (new EnvironmentVariableScope(CarinaDbContextFactory.ConnectionStringVariable, wrongPassword))
        {
            var error = new StringWriter();

            int exitCode = await DbEntryPoint.RunAsync(["--migrate"], error);

            Assert.Equal(DbEntryPoint.MigrationFailedExitCode, exitCode);
            Assert.Contains("Carina.Db --migrate failed", error.ToString(), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task EachMigrationIsSaidAsItIsAppliedThenHowManyWereAndARunWithNothingToApplySaysSo()
    {
        string connectionString = MigrationScratch.ConnectionString("carina_migration_said_test");
        string[] pending = await BroughtToAllButTheLastAsync(connectionString, 2);

        using var scope = new EnvironmentVariableScope(CarinaDbContextFactory.ConnectionStringVariable, connectionString);
        var error = new StringWriter();
        var output = new StringWriter();

        Assert.Equal(DbEntryPoint.SuccessExitCode, await DbEntryPoint.RunAsync(["--migrate"], error, output));
        Assert.Equal(
            [$"Applying migration {pending[0]}.", $"Applying migration {pending[1]}.", "2 migration(s) applied."],
            Lines(output));
        Assert.Empty(error.ToString());

        var again = new StringWriter();

        Assert.Equal(DbEntryPoint.SuccessExitCode, await DbEntryPoint.RunAsync(["--migrate"], error, again));
        Assert.Equal(["Nothing to apply."], Lines(again));
        Assert.Empty(error.ToString());
    }

    [Fact]
    public async Task AMigrationThatFailsPartWaySaysWhichWasUnderwayWhichRanBeforeItAndWhichWereNotReached()
    {
        string connectionString = MigrationScratch.ConnectionString("carina_migration_failed_test");
        string[] pending = await BroughtToAllButTheLastAsync(connectionString, 3);
        await RefuseToWriteDownAsync(connectionString, pending[1]);

        using var scope = new EnvironmentVariableScope(CarinaDbContextFactory.ConnectionStringVariable, connectionString);
        var error = new StringWriter();
        var output = new StringWriter();

        Assert.Equal(DbEntryPoint.MigrationFailedExitCode, await DbEntryPoint.RunAsync(["--migrate"], error, output));
        Assert.Equal(
            [$"Applying migration {pending[0]}.", $"Applying migration {pending[1]}."],
            Lines(output));
        Assert.StartsWith(
            $"Carina.Db --migrate failed while applying {pending[1]} "
            + $"(ran before it in this run: {pending[0]}; not reached: {pending[2]}): ",
            error.ToString(),
            StringComparison.Ordinal);
        Assert.Contains(nameof(PostgresException), error.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AMigrationThatFailsOnItsFirstSaysNoneRanBeforeIt()
    {
        string connectionString = MigrationScratch.ConnectionString("carina_migration_failed_first_test");
        string[] pending = await BroughtToAllButTheLastAsync(connectionString, 1);
        await RefuseToWriteDownAsync(connectionString, pending[0]);

        using var scope = new EnvironmentVariableScope(CarinaDbContextFactory.ConnectionStringVariable, connectionString);
        var error = new StringWriter();

        Assert.Equal(DbEntryPoint.MigrationFailedExitCode, await DbEntryPoint.RunAsync(["--migrate"], error, new StringWriter()));
        Assert.StartsWith(
            $"Carina.Db --migrate failed while applying {pending[0]} (ran before it in this run: none; not reached: none): ",
            error.ToString(),
            StringComparison.Ordinal);
    }

    private static string[] Lines(StringWriter written)
        => written.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);

    private static async Task<string[]> BroughtToAllButTheLastAsync(string connectionString, int left)
    {
        await using CarinaDbContext context = CarinaDbContextFactory.Create(connectionString);
        await context.Database.EnsureDeletedAsync();

        string[] all = [.. context.Database.GetMigrations()];
        await context.GetService<IMigrator>().MigrateAsync(all[^(left + 1)]);

        return all[^left..];
    }

    private static async Task RefuseToWriteDownAsync(string connectionString, string migration)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();

        await using NpgsqlCommand refusing = connection.CreateCommand();
        refusing.CommandText =
            $"ALTER TABLE \"__EFMigrationsHistory\" ADD CONSTRAINT made_up_refusal CHECK (migration_id <> '{migration}')";
        await refusing.ExecuteNonQueryAsync();
    }
}
