extern alias db;

using Carina.Infrastructure.Persistence;

using db::Carina.Db;

using Microsoft.EntityFrameworkCore;

using Npgsql;

namespace Carina.Infrastructure.Tests;

internal static class MigratedTemplate
{
    private const string Template = "carina_repository_template";

    private static readonly SemaphoreSlim Turn = new(1, 1);

    private static bool migrated;

    public static async Task CopyToAsync(string connectionString)
    {
        await Turn.WaitAsync();

        try
        {
            if (!migrated)
            {
                await MigrateAsync(connectionString);
                migrated = true;
            }

            await using CarinaDbContext scratch = CarinaDbContextFactory.Create(connectionString);
            await scratch.Database.EnsureDeletedAsync();
            await CreateAsync(connectionString);
        }
        finally
        {
            Turn.Release();
        }
    }

    private static async Task MigrateAsync(string connectionString)
    {
        string template = new NpgsqlConnectionStringBuilder(connectionString) { Database = Template, Pooling = false }.ConnectionString;

        await using CarinaDbContext context = CarinaDbContextFactory.Create(template);
        await context.Database.EnsureDeletedAsync();
        await context.Database.MigrateAsync();
    }

    private static async Task CreateAsync(string connectionString)
    {
        NpgsqlConnectionStringBuilder scratch = new(connectionString);

        await using NpgsqlConnection server = new(
            new NpgsqlConnectionStringBuilder(connectionString) { Database = "postgres" }.ConnectionString);
        await server.OpenAsync();

        await using NpgsqlCommand copying = new($"CREATE DATABASE \"{scratch.Database}\" TEMPLATE {Template}", server);
        await copying.ExecuteNonQueryAsync();
    }
}
