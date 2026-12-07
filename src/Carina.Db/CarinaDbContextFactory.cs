using System.Reflection;

using Carina.Infrastructure.Persistence;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Carina.Db;

public sealed class CarinaDbContextFactory : IDesignTimeDbContextFactory<CarinaDbContext>
{
    public const string ConnectionStringVariable = "CARINA_DB_CONNECTION";
    public const string MigrationsAssemblyName = "Carina.Db";

    public CarinaDbContext CreateDbContext(string[] args)
        => Create(Environment.GetEnvironmentVariable(ConnectionStringVariable));

    public static CarinaDbContext Create(string? connectionString) => Create(connectionString, null);

    public static CarinaDbContext Create(string? connectionString, Action<string>? applying)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                $"No database connection string: expected environment variable {ConnectionStringVariable} to be set, but it was empty.");
        }

        var builder = new DbContextOptionsBuilder<CarinaDbContext>();
        builder.UseCarinaDatabase(connectionString, npgsql => npgsql.MigrationsAssembly(MigrationsAssemblyName));

        if (applying is not null)
        {
            builder.LogTo(
                (said, _) => said == RelationalEventId.MigrationApplying,
                happening => applying(IdOf(((MigrationEventData)happening).Migration)));
        }

        return new CarinaDbContext(builder.Options);
    }

    private static string IdOf(Migration migration)
        => migration.GetType().GetCustomAttribute<MigrationAttribute>()?.Id ?? migration.GetType().Name;
}
