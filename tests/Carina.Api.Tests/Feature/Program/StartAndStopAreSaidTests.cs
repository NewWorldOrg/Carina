using Carina.Api.Common;
using Carina.Api.Tests.Support;
using Carina.Infrastructure.Logs;
using Carina.TestSupport;

using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Carina.Api.Tests.Feature.Program;

[Trait("Category", "Feature")]
public sealed class StartAndStopAreSaidTests
{
    [Fact(DisplayName = "the running application says which version started and which is stopping, and both are lines the database keeps")]
    public async Task TheRunningApplicationSaysWhichVersionStartedAndWhichIsStopping()
    {
        RecordedStartup log = new();
        string version = DeclaredVersion.Of(typeof(global::Program).Assembly);

        await using (TestingWebApplicationFactory factory = new())
        {
            WebApplicationFactory<global::Program> wired = factory.WithWebHostBuilder(builder =>
                builder.ConfigureTestServices(services => services.AddSingleton<ILoggerProvider>(log)));

            using HttpClient client = wired.CreateClient();

            await Eventually.Happens(
                () => log.By<ProcessRecord>(LogLevel.Information).Count > 0,
                "the application never said it had started");

            Assert.Equal($"Carina {version} started.", Assert.Single(log.By<ProcessRecord>()).Text);
            Assert.DoesNotContain(typeof(ProcessRecord).FullName!, LogLineLoggerProvider.CategoriesNotKept);

            await wired.DisposeAsync();
        }

        Assert.Equal(
            [$"Carina {version} started.", $"Carina {version} is stopping."],
            log.By<ProcessRecord>().Select(line => line.Text));
    }
}
