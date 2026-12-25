extern alias db;

using Carina.Api.Authentication;
using Carina.Api.Tests.Support;
using Carina.Infrastructure.Persistence;

using db::Carina.Db;

using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

using Npgsql;

namespace Carina.Api.Tests.DbIntegration;

public sealed class AppDatabase : IAsyncLifetime
{
    private const string ScratchDatabase = "carina_app_service_test";

    private const string ConnectionStringVariable = "CARINA_DB_CONNECTION";

    public string ConnectionString { get; } = Scratch();

    public async Task InitializeAsync()
    {
        await using CarinaDbContext context = CarinaDbContextFactory.Create(ConnectionString);
        await context.Database.EnsureDeletedAsync();
        await context.Database.MigrateAsync();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    public async Task<NpgsqlConnection> OpenConnectionAsync()
    {
        NpgsqlConnection connection = new(ConnectionString);
        await connection.OpenAsync();

        return connection;
    }

    public RaisedApplication Application(TimeProvider clock, string publicOrigin, Action<IServiceCollection>? also = null)
    {
        ArgumentNullException.ThrowIfNull(clock);

        TestingWebApplicationFactory root = new();
        WebApplicationFactory<Program> built = root.WithWebHostBuilder(builder =>
        {
            builder.UseSetting(TestingWebApplicationFactory.ConnectionStringKey, ConnectionString);
            builder.UseSetting(PublicOrigin.Key, publicOrigin);
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IHostedService>();
                services.AddSingleton(clock);
                also?.Invoke(services);
            });
        });

        return new RaisedApplication(root, built);
    }

    private static string Scratch()
    {
        string? configured = Environment.GetEnvironmentVariable(ConnectionStringVariable);

        if (string.IsNullOrWhiteSpace(configured))
        {
            throw new InvalidOperationException(
                $"DbIntegration tests need {ConnectionStringVariable} pointing at the compose db service.");
        }

        return new NpgsqlConnectionStringBuilder(configured) { Database = ScratchDatabase }.ConnectionString;
    }
}
