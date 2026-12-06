using Carina.Api.Tests.Support;
using Carina.Infrastructure.Logs;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Carina.Api.Tests.Feature.Program;

[Trait("Category", "Feature")]
public sealed class LogLinesKeptInTheDatabaseTests(TestingWebApplicationFactory factory)
    : IClassFixture<TestingWebApplicationFactory>
{
    [Fact(DisplayName = "FR-001: the running application keeps its lines in the database beside its console, through a writer and a job that forgets the old")]
    public void TheRunningApplicationKeepsItsLinesInTheDatabase()
    {
        Assert.Single(factory.Services.GetServices<ILoggerProvider>(), provider => provider is LogLineLoggerProvider);
        Assert.Single(factory.Services.GetServices<IHostedService>(), job => job is LogLineWriterJob);
        Assert.Single(factory.Services.GetServices<IHostedService>(), job => job is LogRetentionJob);
    }

    [Fact(DisplayName = "FR-002: the running application reads the driver's lines through a job of its own")]
    public void TheRunningApplicationReadsTheDriversLines()
    {
        Assert.Single(factory.Services.GetServices<IHostedService>(), job => job is DriverLogReadingJob);
        Assert.NotNull(factory.Services.GetService<DriverLogReadability>());
    }

    [Theory(DisplayName = "FR-003: the running application keeps the lines of every endpoint called, every action run and every SQL command to warnings")]
    [InlineData("Microsoft.AspNetCore.Routing.EndpointMiddleware")]
    [InlineData("Microsoft.AspNetCore.Mvc.Infrastructure.ControllerActionInvoker")]
    [InlineData("Microsoft.EntityFrameworkCore.Database.Command")]
    public void TheRunningApplicationKeepsTheLinesWithNothingToReadToWarnings(string category)
    {
        ILogger logger = factory.Services.GetRequiredService<ILoggerFactory>().CreateLogger(category);

        Assert.Equal((false, true), (logger.IsEnabled(LogLevel.Information), logger.IsEnabled(LogLevel.Warning)));
    }
}
