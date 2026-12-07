using Carina.Api.Common;
using Carina.Api.Tests.Support;
using Carina.Domain.Logs;
using Carina.TestSupport;

using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using LineLevel = Carina.Domain.Logs.LogLevel;
using LogLevel = Microsoft.Extensions.Logging.LogLevel;

namespace Carina.Api.Tests.Feature.Program;

[Trait("Category", "Feature")]
public sealed class StartAndStopAreSaidTests
{
    [Fact(DisplayName = "the running application says which version started and which is stopping, and both lines are in the stored log once it has stopped")]
    public async Task TheRunningApplicationSaysWhichVersionStartedAndWhichIsStopping()
    {
        RecordedStartup log = new();
        HeldLogLines stored = new();
        string version = DeclaredVersion.Of(typeof(global::Program).Assembly);

        await using (TestingWebApplicationFactory factory = new())
        {
            WebApplicationFactory<global::Program> wired = factory.WithWebHostBuilder(builder =>
                builder.ConfigureTestServices(services =>
                {
                    services.AddSingleton<ILoggerProvider>(log);
                    services.AddSingleton<ILogLineRepository>(stored);
                }));

            using HttpClient client = wired.CreateClient();

            await Eventually.Happens(
                () => log.By<ProcessRecord>(LogLevel.Information).Count > 0,
                "the application never said it had started");

            Assert.Equal($"Carina {version} started.", Assert.Single(log.By<ProcessRecord>()).Text);

            await wired.DisposeAsync();
        }

        Assert.Equal(
            [$"Carina {version} started.", $"Carina {version} is stopping."],
            log.By<ProcessRecord>().Select(line => line.Text));
        Assert.Equal(
            [
                (LogSource.Api, LineLevel.Information, $"Carina {version} started."),
                (LogSource.Api, LineLevel.Information, $"Carina {version} is stopping."),
            ],
            stored.Held
                .Where(line => line.Category == typeof(ProcessRecord).FullName)
                .Select(line => (line.Source, line.Level, line.Message)));
    }
}
