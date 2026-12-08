using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

using Carina.Api.Tests.Support;
using Carina.Domain.DriverStatus;
using Carina.Domain.Encodings;
using Carina.Domain.Logs;
using Carina.Infrastructure.Logs;
using Carina.TestSupport;

using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace Carina.Api.Tests.Feature.Logs;

internal sealed class LogsFeature : IAsyncDisposable
{
    public static readonly DateTime Noon = new(2031, 3, 4, 12, 0, 0, DateTimeKind.Utc);

    private readonly TestingWebApplicationFactory factory = new();

    public LogsFeature(Action<IServiceCollection>? arranged = null)
    {
        Built = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IHostedService>();
            services.AddSingleton<TimeProvider>(Clock);
            services.AddSingleton<ILogLineRepository>(Lines);
            services.AddSingleton<ILogSettingsRepository>(Settings);
            services.AddSingleton<IEncodeJobRepository>(Jobs);
            services.AddSingleton<ILogSubjectLabelReader>(Labels);
            services.AddSingleton<ILogRecordingReader>(Recordings);
            services.AddSingleton<IDriverStatusReader>(Driver);
            services.AddSingleton(_ => Limits);
            services.RemoveAll<DriverLogReadability>();
            services.AddSingleton(Readability);
            arranged?.Invoke(services);
        }));

        Client = Built.WithTestScheme().CreateClient();
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(TestAuthenticationHandler.SchemeName, "anything");
    }

    public WebApplicationFactory<global::Program> Built { get; }

    public HttpClient Client { get; }

    public MovingClock Clock { get; } = new(Noon);

    public HeldLogLines Lines { get; } = new();

    public HeldLogSettings Settings { get; } = new();

    public HeldEncodeJobs Jobs { get; } = new();

    public HeldLogSubjectLabels Labels { get; } = new();

    public DriverLogReadability Readability { get; } = new();

    public HeldLogRecordings Recordings { get; } = new();

    public HeldDriverObservation Driver { get; } = new();

    public LogExportLimits Limits { get; set; } = LogExportLimits.Default;

    public async Task<(HttpStatusCode Status, JsonElement Body)> GetAsync(string path)
    {
        using HttpResponseMessage response = await Client.GetAsync(new Uri(path, UriKind.Relative));

        return await ReadAsync(response);
    }

    public async Task<(HttpStatusCode Status, JsonElement Body)> PatchAsync(string path, string json)
    {
        using StringContent content = new(json, System.Text.Encoding.UTF8, "application/json");
        using HttpResponseMessage response = await Client.PatchAsync(new Uri(path, UriKind.Relative), content);

        return await ReadAsync(response);
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await factory.DisposeAsync();
    }

    private static async Task<(HttpStatusCode Status, JsonElement Body)> ReadAsync(HttpResponseMessage response)
    {
        string body = await response.Content.ReadAsStringAsync();

        if (!body.StartsWith('{'))
        {
            return (response.StatusCode, default);
        }

        using var document = JsonDocument.Parse(body);

        return (response.StatusCode, document.RootElement.Clone());
    }
}
