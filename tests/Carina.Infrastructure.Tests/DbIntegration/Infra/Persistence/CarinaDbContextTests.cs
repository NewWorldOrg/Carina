using System.Collections.Concurrent;

using Carina.Domain.Logs;
using Carina.Infrastructure.Persistence;
using Carina.Infrastructure.Tests.Auth;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using Npgsql;

using LineLevel = Carina.Domain.Logs.LogLevel;
using LogLevel = Microsoft.Extensions.Logging.LogLevel;

namespace Carina.Infrastructure.Tests.DbIntegration.Infra.Persistence;

[Collection(RepositoryDatabaseCollection.Name)]
[Trait("Category", "DbIntegration")]
public sealed class CarinaDbContextTests(RepositoryDatabase database)
{
    private const string NothingListensHere =
        "Host=127.0.0.1;Port=1;Database=carina;Username=carina;Password=nobody-answers;Timeout=2";

    private static readonly DateTime Noon = new(2031, 3, 4, 12, 0, 0, DateTimeKind.Utc);

    private static readonly CancellationToken Cancel = CancellationToken.None;

    [Fact(DisplayName = "a write the database refuses is thrown to whoever asked, and the framework says it at Debug and nothing of it as an error")]
    public async Task AWriteTheDatabaseRefusesIsThrownAndTheFrameworkSaysItAtDebug()
    {
        Heard heard = new();
        await using ServiceProvider container = Listening(heard);
        await using AsyncServiceScope scope = container.CreateAsyncScope();
        CarinaDbContext context = scope.ServiceProvider.GetRequiredService<CarinaDbContext>();
        context.Add(LogLine.Rehydrate(0, Noon, LogSource.Api, LineLevel.Error, "Made.Up.Category", "a line holding \0", null, null));

        await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync(Cancel));

        Assert.Contains((LogLevel.Debug, CoreEventId.SaveChangesFailed.Id), heard.OfTheFramework);
        Assert.Contains((LogLevel.Debug, RelationalEventId.CommandError.Id), heard.OfTheFramework);
        Assert.DoesNotContain(heard.OfTheFramework, said => said.Level >= LogLevel.Error);
    }

    [Fact(DisplayName = "a read the database refuses is thrown to whoever asked, and the framework says it at Debug and nothing of it as an error")]
    public async Task AReadTheDatabaseRefusesIsThrownAndTheFrameworkSaysItAtDebug()
    {
        Heard heard = new();
        await using ServiceProvider container = Listening(heard);
        await using AsyncServiceScope scope = container.CreateAsyncScope();
        CarinaDbContext context = scope.ServiceProvider.GetRequiredService<CarinaDbContext>();

        await Assert.ThrowsAsync<PostgresException>(() => context.Set<LogLine>()
            .FromSqlRaw("SELECT * FROM log_lines WHERE 1 / (id - id) = 1")
            .ToListAsync(Cancel));

        Assert.Contains((LogLevel.Debug, CoreEventId.QueryIterationFailed.Id), heard.OfTheFramework);
        Assert.Contains((LogLevel.Debug, RelationalEventId.CommandError.Id), heard.OfTheFramework);
        Assert.DoesNotContain(heard.OfTheFramework, said => said.Level >= LogLevel.Error);
    }

    [Fact(DisplayName = "a database that cannot be reached is thrown to whoever asked, and the framework says it at Debug and nothing of it as an error")]
    public async Task ADatabaseThatCannotBeReachedIsThrownAndTheFrameworkSaysItAtDebug()
    {
        Heard heard = new();
        await using ServiceProvider container = RepositoryDatabase.Container(
            NothingListensHere,
            SealingKeys.Fresh(),
            replace => Listen(replace, heard));
        await using AsyncServiceScope scope = container.CreateAsyncScope();
        CarinaDbContext context = scope.ServiceProvider.GetRequiredService<CarinaDbContext>();

        await Assert.ThrowsAnyAsync<Exception>(() => context.Set<LogLine>().ToListAsync(Cancel));

        Assert.Contains((LogLevel.Debug, RelationalEventId.ConnectionError.Id), heard.OfTheFramework);
        Assert.DoesNotContain(heard.OfTheFramework, said => said.Level >= LogLevel.Error);
    }

    [Fact(DisplayName = "no key of the model carries a constant default value, so the framework has nothing to warn of when it builds the model at start-up")]
    public async Task NoKeyOfTheModelCarriesAConstantDefaultValue()
    {
        await using ServiceProvider container = database.Infrastructure();
        await using AsyncServiceScope scope = container.CreateAsyncScope();
        CarinaDbContext context = scope.ServiceProvider.GetRequiredService<CarinaDbContext>();

        string[] defaulted =
        [
            .. context.GetService<IDesignTimeModel>().Model.GetEntityTypes()
                .SelectMany(entity => entity.GetKeys().SelectMany(key => key.Properties))
                .Where(property => property.FindAnnotation(RelationalAnnotationNames.DefaultValue)?.Value is not null)
                .Select(property => $"{property.DeclaringType.ClrType.Name}.{property.Name}")
                .Distinct()
                .Order(StringComparer.Ordinal),
        ];

        Assert.Empty(defaulted);
    }

    private static void Listen(IServiceCollection services, Heard heard)
        => services.AddLogging(logging => logging.SetMinimumLevel(LogLevel.Trace).AddProvider(heard));

    private ServiceProvider Listening(Heard heard) => database.Infrastructure(replace => Listen(replace, heard));

    private sealed class Heard : ILoggerProvider
    {
        private readonly ConcurrentQueue<(string Category, LogLevel Level, int Event)> said = new();

        public IReadOnlyList<(LogLevel Level, int Event)> OfTheFramework
            =>
            [
                .. said
                    .Where(line => line.Category.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal))
                    .Select(line => (line.Level, line.Event)),
            ];

        public ILogger CreateLogger(string categoryName) => new Listener(said, categoryName);

        public void Dispose()
        {
        }

        private sealed class Listener(
            ConcurrentQueue<(string Category, LogLevel Level, int Event)> said,
            string category) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull
                => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(
                LogLevel logLevel,
                Microsoft.Extensions.Logging.EventId eventId,
                TState state,
                Exception? exception,
                Func<TState, Exception?, string> formatter)
                => said.Enqueue((category, logLevel, eventId.Id));
        }
    }
}
