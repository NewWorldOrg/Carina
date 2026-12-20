using Carina.Infrastructure.Persistence;

using Microsoft.EntityFrameworkCore;

using Npgsql;

namespace Carina.Db.Tests.DbIntegration.Infra.Persistence;

[Collection(ConnectionEnvironmentCollection.Name)]
[Trait("Category", "DbIntegration")]
public sealed class PersistenceSchemaTests
{
    [Fact]
    public async Task AppliesEveryMigrationToAnEmptyDatabase()
    {
        await using CarinaDbContext context = CarinaDbContextFactory.Create(MigrationScratch.ConnectionString());
        await context.Database.EnsureDeletedAsync();

        await context.Database.MigrateAsync();

        string[] applied = (await context.Database.GetAppliedMigrationsAsync()).ToArray();
        Assert.EndsWith("_Initial", applied[0], StringComparison.Ordinal);
        Assert.Equal(context.Database.GetMigrations(), applied);
        Assert.Empty(await context.Database.GetPendingMigrationsAsync());

        Assert.False(context.Database.HasPendingModelChanges());
    }

    [Fact]
    public async Task ReRunningTheMigrationsIsIdempotent()
    {
        await using CarinaDbContext context = CarinaDbContextFactory.Create(MigrationScratch.ConnectionString());
        await context.Database.EnsureDeletedAsync();
        await context.Database.MigrateAsync();
        string[] firstRun = (await context.Database.GetAppliedMigrationsAsync()).ToArray();

        await context.Database.MigrateAsync();

        Assert.Equal(firstRun, await context.Database.GetAppliedMigrationsAsync());
    }

    [Fact]
    public async Task EveryFunctionTheMigrationsInstallSearchesASchemaItNamesItself()
    {
        string scratch = MigrationScratch.ConnectionString();
        await using (CarinaDbContext context = CarinaDbContextFactory.Create(scratch))
        {
            await context.Database.EnsureDeletedAsync();
            await context.Database.MigrateAsync();
        }

        await using var connection = new NpgsqlConnection(scratch);
        await connection.OpenAsync();
        await using var asking = new NpgsqlCommand(
            """
            SELECT installed.oid::regprocedure::text
            FROM pg_proc AS installed
            JOIN pg_namespace AS home ON home.oid = installed.pronamespace
            WHERE home.nspname NOT IN ('pg_catalog', 'information_schema')
              AND NOT EXISTS (
                  SELECT 1 FROM pg_depend AS shipped
                  WHERE shipped.classid = 'pg_proc'::regclass
                    AND shipped.objid = installed.oid
                    AND shipped.deptype = 'e')
              AND NOT EXISTS (
                  SELECT 1 FROM unnest(installed.proconfig) AS setting
                  WHERE setting LIKE 'search_path=%')
            ORDER BY 1
            """,
            connection);
        var leaning = new List<string>();

        await using NpgsqlDataReader reader = await asking.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            leaning.Add(reader.GetString(0));
        }

        Assert.Empty(leaning);
    }
}
