using System.Net;
using System.Text.Json;

using Carina.Api.Authentication;
using Carina.Domain.Auth;
using Carina.TestSupport;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Net.Http.Headers;

namespace Carina.Api.Tests.Support;

internal sealed class ForwardedProxyProbe : IAsyncDisposable
{
    public const string Password = "a password long enough";

    public const string ProxyAddress = "10.42.0.9";

    private readonly TestingWebApplicationFactory factory = new();

    private ForwardedProxyProbe(string? knownProxies, string arrivingFrom)
    {
        WebApplicationFactory<Program> wired = factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting(TrustedProxies.ProxiesKey, knownProxies ?? string.Empty);
            builder.ConfigureTestServices(services =>
            {
                services.AddSingleton<ILoggerProvider>(Heard);
                services.AddSingleton<IStartupFilter>(new ArrivingFrom(IPAddress.Parse(arrivingFrom)));
                services.AddSingleton<IAuthSessionRepository>(Sessions);
                services.AddSingleton<ILocalAccountRepository>(Accounts);
                services.AddSingleton<IOidcSettingsRepository>(Settings);
                services.AddSingleton<IPasswordHasher>(Hasher);
            });
        });

        Client = Behind(wired);
        Signed = Behind(wired.WithTestScheme());
        Signed.DefaultRequestHeaders.Authorization =
            new System.Net.Http.Headers.AuthenticationHeaderValue("Test", "anything");

        Accounts.Account = LocalAccount.Bootstrap(
            FirstCredentials.Username,
            Hasher.Hash(Password, PasswordHashPolicy.Default),
            DateTime.UtcNow);
    }

    public RecordedStartup Heard { get; } = new();

    public HeldAuthSessions Sessions { get; } = new();

    public HeldLocalAccount Accounts { get; } = new();

    public HeldOidcSettings Settings { get; } = new();

    public QuickPasswordHasher Hasher { get; } = new();

    public HttpClient Client { get; }

    public HttpClient Signed { get; }

    public static ForwardedProxyProbe TrustingItsProxy() => new(ProxyAddress, ProxyAddress);

    public static ForwardedProxyProbe TrustingNothing() => new(null, ProxyAddress);

    public static ForwardedProxyProbe TrustingSomeoneElse() => new("10.42.0.8", ProxyAddress);

    public Task<HttpResponseMessage> LogInAsync()
        => Client.PostAsJsonAsync(
            new Uri("/api/auth/login", UriKind.Relative),
            new { username = FirstCredentials.Username, password = Password });

    public async Task<HttpResponseMessage> LogInWrongAsync(string forwardedFor, string origin)
    {
        using var asking = new HttpRequestMessage(HttpMethod.Post, new Uri("/api/auth/login", UriKind.Relative))
        {
            Content = JsonContent.Create(new { username = FirstCredentials.Username, password = "not the password at all" }),
        };
        asking.Headers.Add("X-Forwarded-For", forwardedFor);
        asking.Headers.Add(HeaderNames.Origin, origin);

        return await Client.SendAsync(asking);
    }

    public Task<HttpResponseMessage> ReadConfigAsync()
        => Signed.GetAsync(new Uri($"/{OidcHandshake.ConfigRoute}", UriKind.Relative));

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        Signed.Dispose();
        await factory.DisposeAsync();
    }

    private static HttpClient Behind(WebApplicationFactory<Program> wired)
    {
        HttpClient client = wired.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("http://localhost"),
            AllowAutoRedirect = false,
        });

        client.DefaultRequestHeaders.Remove(HeaderNames.Origin);
        client.DefaultRequestHeaders.Add(HeaderNames.Origin, "https://localhost");
        client.DefaultRequestHeaders.Add("X-Forwarded-Proto", "https");

        return client;
    }
}
