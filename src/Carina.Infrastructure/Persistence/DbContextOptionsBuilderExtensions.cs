using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;

using Npgsql.EntityFrameworkCore.PostgreSQL.Infrastructure;

namespace Carina.Infrastructure.Persistence;

public static class DbContextOptionsBuilderExtensions
{
    public static DbContextOptionsBuilder UseCarinaDatabase(
        this DbContextOptionsBuilder builder,
        string? connectionString,
        Action<NpgsqlDbContextOptionsBuilder>? configureNpgsql = null)
        => builder
            .UseNpgsql(connectionString, configureNpgsql)
            .UseSnakeCaseNamingConvention()
            .ConfigureWarnings(events => events.Log(
                (CoreEventId.SaveChangesFailed, LogLevel.Debug),
                (CoreEventId.QueryIterationFailed, LogLevel.Debug),
                (RelationalEventId.CommandError, LogLevel.Debug),
                (RelationalEventId.ConnectionError, LogLevel.Debug)));
}
