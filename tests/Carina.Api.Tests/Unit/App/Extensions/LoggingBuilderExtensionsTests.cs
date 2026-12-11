using Carina.Api.Extensions;
using Carina.Infrastructure.Logs;
using Carina.TestSupport;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using LogLine = Carina.Domain.Logs.LogLine;

namespace Carina.Api.Tests.Unit.App.Extensions;

[Trait("Category", "Unit")]
public sealed class LoggingBuilderExtensionsTests
{
    private const string ClientCategory = "System.Net.Http.HttpClient.Default.LogicalHandler";

    [Theory(DisplayName = "BR-NA-003: the lines of an outgoing request below a warning are kept out, whatever level is configured")]
    [InlineData(LogLevel.Trace, false)]
    [InlineData(LogLevel.Debug, false)]
    [InlineData(LogLevel.Information, false)]
    [InlineData(LogLevel.Warning, true)]
    [InlineData(LogLevel.Error, true)]
    public void TheLinesOfAnOutgoingRequestBelowAWarningAreKeptOut(LogLevel level, bool written)
    {
        using ServiceProvider provider = TurnedUpToItsFinest();

        ILogger logger = provider.GetRequiredService<ILoggerFactory>().CreateLogger(ClientCategory);

        Assert.Equal(written, logger.IsEnabled(level));
    }

    [Fact(DisplayName = "BR-NA-003: keeping the lines of an outgoing request out leaves every other category as configured")]
    public void KeepingTheLinesOfAnOutgoingRequestOutLeavesEveryOtherCategoryAsConfigured()
    {
        using ServiceProvider provider = TurnedUpToItsFinest();

        ILogger logger = provider.GetRequiredService<ILoggerFactory>().CreateLogger("Carina.Infrastructure.Notifications.Anything");

        Assert.True(logger.IsEnabled(LogLevel.Trace));
    }

    [Theory(DisplayName = "FR-003: the lines of every endpoint called, every action run, every SQL command and every request with no CORS policy below a warning are kept out, whatever level is configured")]
    [InlineData("Microsoft.AspNetCore.Routing.EndpointMiddleware")]
    [InlineData("Microsoft.AspNetCore.Mvc.Infrastructure.ControllerActionInvoker")]
    [InlineData("Microsoft.AspNetCore.Mvc.Infrastructure.ObjectResultExecutor")]
    [InlineData("Microsoft.AspNetCore.Mvc.StatusCodeResult")]
    [InlineData("Microsoft.EntityFrameworkCore.Database.Command")]
    [InlineData("Microsoft.AspNetCore.Cors.Infrastructure.CorsMiddleware")]
    public void TheLinesWithNothingToReadBelowAWarningAreKeptOut(string category)
    {
        using ServiceProvider provider = TurnedUpToItsFinest();

        ILogger logger = provider.GetRequiredService<ILoggerFactory>().CreateLogger(category);

        Assert.Equal(
            [false, false, false, true, true, true],
            new[] { LogLevel.Trace, LogLevel.Debug, LogLevel.Information, LogLevel.Warning, LogLevel.Error, LogLevel.Critical }.Select(logger.IsEnabled));
    }

    [Fact(DisplayName = "FR-003: keeping the lines with nothing to read out leaves the routing lines of an endpoint matched and the other database lines as configured")]
    public void KeepingTheLinesWithNothingToReadOutLeavesTheNeighboursAsConfigured()
    {
        using ServiceProvider provider = TurnedUpToItsFinest();
        ILoggerFactory loggers = provider.GetRequiredService<ILoggerFactory>();

        Assert.True(loggers.CreateLogger("Microsoft.EntityFrameworkCore.Database.Connection").IsEnabled(LogLevel.Information));
        Assert.True(loggers.CreateLogger("Microsoft.AspNetCore.Routing.EndpointRoutingMiddleware").IsEnabled(LogLevel.Information));
    }

    [Theory(DisplayName = "FR-003: with no level configured for the framework, its lines below a warning are kept out, whether or not a settings file was read")]
    [InlineData("Microsoft.AspNetCore.Mvc.StatusCodeResult")]
    [InlineData("Microsoft.AspNetCore.Mvc.ChallengeResult")]
    [InlineData("Microsoft.AspNetCore.Server.Kestrel.Connections")]
    [InlineData("Microsoft.AspNetCore.Cors.Infrastructure.CorsService")]
    [InlineData("Microsoft.AspNetCore.Routing.EndpointRoutingMiddleware")]
    public void WithNoLevelConfiguredTheLinesOfTheFrameworkBelowAWarningAreKeptOut(string category)
    {
        using ServiceProvider provider = WithNothingConfigured();

        ILogger logger = provider.GetRequiredService<ILoggerFactory>().CreateLogger(category);

        Assert.Equal(
            [false, false, false, true, true, true],
            new[] { LogLevel.Trace, LogLevel.Debug, LogLevel.Information, LogLevel.Warning, LogLevel.Error, LogLevel.Critical }.Select(logger.IsEnabled));
    }

    [Theory(DisplayName = "FR-003: holding the framework to warnings leaves the lines of the host starting and stopping, of the database and of this application at information")]
    [InlineData("Microsoft.Hosting.Lifetime")]
    [InlineData("Microsoft.EntityFrameworkCore.Model.Validation")]
    [InlineData("Carina.Made.Up.Category")]
    public void HoldingTheFrameworkToWarningsLeavesTheOthersAtInformation(string category)
    {
        using ServiceProvider provider = WithNothingConfigured();

        ILogger logger = provider.GetRequiredService<ILoggerFactory>().CreateLogger(category);

        Assert.True(logger.IsEnabled(LogLevel.Information));
        Assert.False(logger.IsEnabled(LogLevel.Debug));
    }

    [Theory(DisplayName = "FR-003: a level configured for the framework, or for all of Microsoft, is the level its lines are written from, and the lines with nothing to read stay out")]
    [InlineData("Microsoft.AspNetCore")]
    [InlineData("Microsoft")]
    [InlineData("Microsoft.*")]
    public void ALevelConfiguredForTheFrameworkIsTheLevelItsLinesAreWrittenFrom(string configured)
    {
        using ServiceProvider provider = new ServiceCollection()
            .AddLogging(logging => logging
                .AddProvider(new Hearing())
                .AddFilter(configured, LogLevel.Debug)
                .KeepRequestLinesOut())
            .BuildServiceProvider();
        ILoggerFactory loggers = provider.GetRequiredService<ILoggerFactory>();

        Assert.True(loggers.CreateLogger("Microsoft.AspNetCore.Server.Kestrel.Connections").IsEnabled(LogLevel.Debug));
        Assert.False(loggers.CreateLogger("Microsoft.AspNetCore.Mvc.StatusCodeResult").IsEnabled(LogLevel.Information));
        Assert.False(loggers.CreateLogger("Microsoft.AspNetCore.Hosting.Diagnostics").IsEnabled(LogLevel.Information));
    }

    [Fact(DisplayName = "FR-003: a level configured for one part of the framework opens that part and leaves the rest of the framework at warnings")]
    public void ALevelConfiguredForOnePartOfTheFrameworkLeavesTheRestAtWarnings()
    {
        using ServiceProvider provider = new ServiceCollection()
            .AddLogging(logging => logging
                .AddProvider(new Hearing())
                .AddFilter("Microsoft.AspNetCore.DataProtection", LogLevel.Debug)
                .KeepRequestLinesOut())
            .BuildServiceProvider();
        ILoggerFactory loggers = provider.GetRequiredService<ILoggerFactory>();

        Assert.True(loggers.CreateLogger("Microsoft.AspNetCore.DataProtection.KeyManagement.XmlKeyManager").IsEnabled(LogLevel.Debug));
        Assert.False(loggers.CreateLogger("Microsoft.AspNetCore.Server.Kestrel.Connections").IsEnabled(LogLevel.Information));
    }

    [Fact(DisplayName = "FR-003: a level configured for one way out only leaves the framework at warnings on every other way out")]
    public void ALevelConfiguredForOneWayOutLeavesTheFrameworkAtWarningsOnTheOthers()
    {
        using ServiceProvider provider = new ServiceCollection()
            .AddSingleton<TimeProvider>(new HandTurnedClock())
            .AddLogging(logging => logging
                .AddFilter<Hearing>("Microsoft.AspNetCore", LogLevel.Debug)
                .KeepLinesInTheDatabase()
                .KeepRequestLinesOut())
            .BuildServiceProvider();
        ILogger logger = provider.GetRequiredService<ILoggerFactory>().CreateLogger("Microsoft.AspNetCore.Server.Kestrel.Connections");

        Assert.False(logger.IsEnabled(LogLevel.Information));
        Assert.True(logger.IsEnabled(LogLevel.Warning));
    }

    [Fact(DisplayName = "FR-001: a line from information up is held to be written to the database, and a finer one is not")]
    public void ALineFromInformationUpIsHeldToBeWrittenToTheDatabase()
    {
        using ServiceProvider provider = KeepingLines();
        ILogger logger = provider.GetRequiredService<ILoggerFactory>().CreateLogger("Carina.Made.Up.Category");

        logger.LogDebug("A made-up line too fine to keep.");
        logger.LogInformation("A made-up line to keep.");

        LogLine line = Assert.Single(provider.GetRequiredService<LogLineBuffer>().Take(10));
        Assert.Equal(("Carina.Made.Up.Category", "A made-up line to keep."), (line.Category, line.Message));
    }

    [Fact(DisplayName = "FR-003: a SQL command below a warning is not held to be written to the database, and one at a warning is")]
    public void ASqlCommandBelowAWarningIsNotHeldToBeWrittenToTheDatabase()
    {
        using ServiceProvider provider = KeepingLines();
        ILogger logger = provider.GetRequiredService<ILoggerFactory>().CreateLogger("Microsoft.EntityFrameworkCore.Database.Command");

        logger.LogInformation("SELECT 1");
        logger.LogWarning("A made-up command that went wrong.");

        Assert.Equal(["A made-up command that went wrong."], provider.GetRequiredService<LogLineBuffer>().Take(10).Select(line => line.Message));
    }

    private static ServiceProvider KeepingLines()
        => new ServiceCollection()
            .AddSingleton<TimeProvider>(new HandTurnedClock())
            .AddLogging(logging => logging
                .SetMinimumLevel(LogLevel.Trace)
                .AddFilter("Microsoft", LogLevel.Trace)
                .KeepLinesInTheDatabase()
                .KeepRequestLinesOut())
            .BuildServiceProvider();

    [Fact(DisplayName = "FR-003: a lower level configured as the default opens this application and leaves the framework at warnings, since it does not name the framework")]
    public void ALowerDefaultLevelLeavesTheFrameworkAtWarnings()
    {
        using ServiceProvider provider = new ServiceCollection()
            .AddLogging(logging => logging
                .AddProvider(new Hearing())
                .AddFilter((string?)null, LogLevel.Debug)
                .KeepRequestLinesOut())
            .BuildServiceProvider();
        ILoggerFactory loggers = provider.GetRequiredService<ILoggerFactory>();

        Assert.True(loggers.CreateLogger("Carina.Made.Up.Category").IsEnabled(LogLevel.Debug));
        Assert.False(loggers.CreateLogger("Microsoft.AspNetCore.Server.Kestrel.Connections").IsEnabled(LogLevel.Information));
        Assert.True(loggers.CreateLogger("Microsoft.AspNetCore.Server.Kestrel.Connections").IsEnabled(LogLevel.Warning));
    }

    [Theory(DisplayName = "FR-003: a default level stricter than warnings is not loosened for the framework")]
    [InlineData(LogLevel.Error)]
    [InlineData(LogLevel.None)]
    public void ADefaultLevelStricterThanWarningsHoldsForTheFrameworkToo(LogLevel asked)
    {
        using ServiceProvider provider = new ServiceCollection()
            .AddLogging(logging => logging
                .AddProvider(new Hearing())
                .AddFilter((string?)null, asked)
                .KeepRequestLinesOut())
            .BuildServiceProvider();
        ILogger framework = provider.GetRequiredService<ILoggerFactory>().CreateLogger("Microsoft.AspNetCore.Server.Kestrel.Connections");

        Assert.False(framework.IsEnabled(LogLevel.Warning));
        Assert.Equal(asked is LogLevel.Error, framework.IsEnabled(LogLevel.Error));
    }

    [Fact(DisplayName = "FR-003: a minimum level stricter than warnings is not loosened for the framework")]
    public void AMinimumLevelStricterThanWarningsHoldsForTheFrameworkToo()
    {
        using ServiceProvider provider = new ServiceCollection()
            .AddLogging(logging => logging
                .AddProvider(new Hearing())
                .SetMinimumLevel(LogLevel.Error)
                .KeepRequestLinesOut())
            .BuildServiceProvider();
        ILogger framework = provider.GetRequiredService<ILoggerFactory>().CreateLogger("Microsoft.AspNetCore.Server.Kestrel.Connections");

        Assert.False(framework.IsEnabled(LogLevel.Warning));
        Assert.True(framework.IsEnabled(LogLevel.Error));
    }

    private static ServiceProvider WithNothingConfigured()
        => new ServiceCollection()
            .AddLogging(logging => logging
                .AddProvider(new Hearing())
                .KeepRequestLinesOut())
            .BuildServiceProvider();

    private static ServiceProvider TurnedUpToItsFinest()
        => new ServiceCollection()
            .AddLogging(logging => logging
                .AddProvider(new Hearing())
                .SetMinimumLevel(LogLevel.Trace)
                .AddFilter("System.Net.Http", LogLevel.Trace)
                .AddFilter("Microsoft", LogLevel.Trace)
                .AddFilter<Hearing>("System.Net.Http.HttpClient", LogLevel.Trace)
                .KeepRequestLinesOut())
            .BuildServiceProvider();

    private sealed class Hearing : ILoggerProvider
    {
        public ILogger CreateLogger(string categoryName) => new Everything();

        public void Dispose()
        {
        }

        private sealed class Everything : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull
                => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(
                LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
            }
        }
    }
}
