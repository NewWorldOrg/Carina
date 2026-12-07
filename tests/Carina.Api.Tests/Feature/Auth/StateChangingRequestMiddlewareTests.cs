using System.Net;
using System.Text.Json;

using Carina.Api.Authentication;
using Carina.Api.Common;
using Carina.Api.Tests.Support;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;

namespace Carina.Api.Tests.Feature.Auth;

[Trait("Category", "Feature")]
public sealed class StateChangingRequestMiddlewareTests(TestingWebApplicationFactory factory)
    : IClassFixture<TestingWebApplicationFactory>
{
    private const int TheStateChangingSurfacesThisRepositoryHadWhenTheSweepWasWritten = 36;

    private const string Elsewhere = "https://elsewhere.example";

    private static readonly Uri Restart = new("/api/driver/restart", UriKind.Relative);

    private static readonly Uri Status = new("/api/driver/status", UriKind.Relative);

    [Fact]
    public async Task BrLa002EveryStateChangingSurfaceRefusesARequestNamingNoOrigin()
    {
        await SweepAsync(
            (surface, client) => SendingAsync(client, surface, origin: null, BodyOrdinarilySentTo(surface)),
            (surface, status) => status == HttpStatusCode.Forbidden
                ? null
                : $"{surface} answered {(int)status} to a request naming no origin");
    }

    [Fact]
    public async Task BrLa002EveryStateChangingSurfaceRefusesARequestNamingAnotherOrigin()
    {
        await SweepAsync(
            (surface, client) => SendingAsync(client, surface, Elsewhere, BodyOrdinarilySentTo(surface)),
            (surface, status) => status == HttpStatusCode.Forbidden
                ? null
                : $"{surface} answered {(int)status} to a request naming another origin");
    }

    [Fact]
    public async Task BrLa002EveryStateChangingSurfaceRefusesABodyAFormCouldHavePosted()
    {
        await SweepAsync(
            (surface, client) => SendingAsync(client, surface, Here(client), Form()),
            (surface, status) => status == HttpStatusCode.UnsupportedMediaType
                ? null
                : $"{surface} answered {(int)status} to a form body");
    }

    [Fact]
    public async Task BrLa002EverySurfaceAskedForAJsonBodyRefusesARequestCarryingNone()
    {
        await SweepAsync(
            (surface, client) => SendingAsync(client, surface, Here(client), content: null),
            (surface, status) =>
            {
                bool asksForJson = EndpointRules.GuardsRequiredBy(surface.Method, carriesABody: false)
                    .Contains(StateChangeGuard.JsonBody);

                if (asksForJson && status != HttpStatusCode.UnsupportedMediaType)
                {
                    return $"{surface} answered {(int)status} to a request carrying no content type";
                }

                if (!asksForJson && status is HttpStatusCode.UnsupportedMediaType or HttpStatusCode.Forbidden)
                {
                    return $"{surface} answered {(int)status} to a bodiless request that named this origin";
                }

                return null;
            });
    }

    [Fact]
    public void TheSweepReadsTheSameGuardTableForEveryMethodItSends()
    {
        IReadOnlyList<RoutedSurface> changing = [.. Inventory().Where(ChangesState)];

        Assert.True(
            changing.Count >= TheStateChangingSurfacesThisRepositoryHadWhenTheSweepWasWritten,
            $"the sweep read {changing.Count} surfaces, which is fewer than it was written against");
        Assert.All(
            changing,
            surface => Assert.Contains(
                StateChangeGuard.Origin,
                EndpointRules.GuardsRequiredBy(surface.Method, carriesABody: false)));
    }

    [Fact]
    public async Task ARequestFromThisOriginCarryingJsonReachesTheEndpoint()
    {
        using HttpClient client = factory.CreateAuthenticatedClient();

        using HttpResponseMessage response = await client.PostAsync(Restart, Json());

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
    }

    [Fact]
    public async Task ARequestNamingNoOriginIsRefused()
    {
        using HttpClient client = factory.CreateAuthenticatedClient();
        client.DefaultRequestHeaders.Remove(HeaderNames.Origin);

        using HttpResponseMessage response = await client.PostAsync(Restart, Json());

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.False(await SucceededAsync(response));
    }

    [Theory]
    [InlineData("https://elsewhere.example")]
    [InlineData("http://localhost.elsewhere.example")]
    [InlineData("null")]
    public async Task ARequestNamingAnotherOriginIsRefused(string origin)
    {
        using HttpClient client = factory.CreateAuthenticatedClient();
        client.DefaultRequestHeaders.Remove(HeaderNames.Origin);
        client.DefaultRequestHeaders.Add(HeaderNames.Origin, origin);

        using HttpResponseMessage response = await client.PostAsync(Restart, Json());

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact(DisplayName = "a state-changing request naming another origin is one warning with the origin it named and the one this is read as, once a minute for the same agent")]
    public async Task ARequestNamingAnotherOriginIsOneWarningOnceAMinuteForTheSameAgent()
    {
        RecordedStartup log = new();
        await using TestingWebApplicationFactory own = new();
        using HttpClient client = own
            .WithWebHostBuilder(builder => builder.ConfigureTestServices(services => services.AddSingleton<ILoggerProvider>(log)))
            .CreateAuthenticatedClient();
        client.DefaultRequestHeaders.Remove(HeaderNames.Origin);
        client.DefaultRequestHeaders.Add(HeaderNames.Origin, Elsewhere);
        client.DefaultRequestHeaders.UserAgent.ParseAdd("a-made-up-agent/1.0");

        using HttpResponseMessage first = await client.PostAsync(Restart, Json());
        using HttpResponseMessage second = await client.PostAsync(Restart, Json());

        Assert.Equal(
            (HttpStatusCode.Forbidden, HttpStatusCode.Forbidden),
            (first.StatusCode, second.StatusCode));

        SaidLine said = Assert.Single(log.By<StateChangingRequestMiddleware>());

        Assert.Equal((LogLevel.Warning, string.Empty), (said.Level, said.Thrown));
        Assert.Equal(
            ("POST", "/api/driver/restart", Elsewhere, Here(client)),
            (said.Only("Method"), said.Only("Route"), said.Only("Origin"), said.Only("Here")));
        Assert.Equal(
            $"POST /api/driver/restart was refused because its Origin {Elsewhere} is not this one, which is read as {Here(client)}. "
            + "The same refusal from the same agent is said once a minute.",
            said.Text);
    }

    [Fact(DisplayName = "an origin that would break the line it is written in is written without what cannot be printed, and one that named none is written as unsaid")]
    public async Task AnOriginThatWouldBreakTheLineIsWrittenWithoutWhatCannotBePrinted()
    {
        RecordedStartup log = new();
        await using TestingWebApplicationFactory own = new();
        WebApplicationFactory<global::Program> wired = own
            .WithWebHostBuilder(builder => builder.ConfigureTestServices(services => services.AddSingleton<ILoggerProvider>(log)));
        using HttpClient forging = wired.CreateAuthenticatedClient();
        forging.DefaultRequestHeaders.Remove(HeaderNames.Origin);
        forging.DefaultRequestHeaders.TryAddWithoutValidation(HeaderNames.Origin, $"https://caf\u00e9.example/{new string('a', 200)}");
        forging.DefaultRequestHeaders.UserAgent.ParseAdd("a-forging-agent/1.0");
        using HttpClient silent = wired.CreateAuthenticatedClient();
        silent.DefaultRequestHeaders.Remove(HeaderNames.Origin);
        silent.DefaultRequestHeaders.UserAgent.ParseAdd("a-silent-agent/1.0");

        using HttpResponseMessage forged = await forging.PostAsync(Restart, Json());
        using HttpResponseMessage unnamed = await silent.PostAsync(Restart, Json());

        IReadOnlyList<SaidLine> said = log.By<StateChangingRequestMiddleware>();

        Assert.Equal(2, said.Count);
        Assert.Equal(StateChangingRequestMiddleware.LongestOrigin, said[0].Only("Origin").Length);
        Assert.All(said[0].Only("Origin"), letter => Assert.InRange(letter, ' ', '~'));
        Assert.Equal(PrintableText.Unsaid, said[1].Only("Origin"));
    }

    [Fact(DisplayName = "a body that is not JSON is refused without a line, because the answer already says what to send")]
    public async Task ABodyThatIsNotJsonIsRefusedWithoutALine()
    {
        RecordedStartup log = new();
        await using TestingWebApplicationFactory own = new();
        using HttpClient client = own
            .WithWebHostBuilder(builder => builder.ConfigureTestServices(services => services.AddSingleton<ILoggerProvider>(log)))
            .CreateAuthenticatedClient();

        using HttpResponseMessage response = await client.PostAsync(Restart, Form());

        Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
        Assert.Empty(log.By<StateChangingRequestMiddleware>());
    }

    [Fact]
    public async Task AFormPostIsRefusedEvenWhereTheEndpointReadsNoBody()
    {
        using HttpClient client = factory.CreateAuthenticatedClient();
        using var form = new StringContent("anything=1", System.Text.Encoding.UTF8, "application/x-www-form-urlencoded");

        using HttpResponseMessage response = await client.PostAsync(Restart, form);

        Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
        Assert.False(await SucceededAsync(response));
    }

    [Fact]
    public async Task ARequestCarryingNoContentTypeAtAllIsRefused()
    {
        using HttpClient client = factory.CreateAuthenticatedClient();

        using HttpResponseMessage response = await client.PostAsync(Restart, content: null);

        Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
    }

    [Theory]
    [InlineData("text/plain")]
    [InlineData("multipart/form-data")]
    public async Task ABodyAnotherSiteCanPostWithoutBeingLetThroughFirstIsRefused(string type)
    {
        using HttpClient client = factory.CreateAuthenticatedClient();
        using var content = new StringContent("anything=1", System.Text.Encoding.UTF8, type);

        using HttpResponseMessage response = await client.PostAsync(Restart, content);

        Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
        Assert.False(await SucceededAsync(response));
    }

    [Theory]
    [InlineData("DELETE", "/api/auth/sessions/anything")]
    [InlineData("PUT", "/api/auth/oidc-config")]
    public async Task ADestructiveRequestNamingAnotherOriginIsRefusedWhateverItsMethod(string method, string path)
    {
        using HttpClient client = factory.CreateAuthenticatedClient();
        client.DefaultRequestHeaders.Remove(HeaderNames.Origin);
        client.DefaultRequestHeaders.Add(HeaderNames.Origin, "https://elsewhere.example");

        using HttpResponseMessage response = await SendingAsync(client, method, path, Json());

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Theory]
    [InlineData("DELETE", "/api/auth/sessions/anything")]
    [InlineData("PUT", "/api/auth/oidc-config")]
    public async Task ADestructiveRequestCarryingAFormIsRefusedWhateverItsMethod(string method, string path)
    {
        using HttpClient client = factory.CreateAuthenticatedClient();
        using var form = new StringContent("anything=1", System.Text.Encoding.UTF8, "application/x-www-form-urlencoded");

        using HttpResponseMessage response = await SendingAsync(client, method, path, form);

        Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
    }

    [Fact]
    public async Task AReadFromAnotherOriginIsLeftAlone()
    {
        using HttpClient client = factory.CreateAuthenticatedClient();
        client.DefaultRequestHeaders.Remove(HeaderNames.Origin);
        client.DefaultRequestHeaders.Add(HeaderNames.Origin, "https://elsewhere.example");

        using HttpResponseMessage response = await client.GetAsync(Status);

        Assert.NotEqual(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.NotEqual(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
    }

    [Fact]
    public async Task AMethodTheEndpointDoesNotAnswerIsStillToldSo()
    {
        using HttpClient client = factory.CreateAuthenticatedClient();

        using HttpResponseMessage response = await client.PostAsync(Status, content: null);

        Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
    }

    private async Task SweepAsync(
        Func<RoutedSurface, HttpClient, Task<HttpResponseMessage>> asking,
        Func<RoutedSurface, HttpStatusCode, string?> judging)
    {
        using HttpClient client = factory.CreateAuthenticatedClient();
        client.DefaultRequestHeaders.Remove(HeaderNames.Origin);
        var wrong = new List<string>();
        int asked = 0;

        foreach (RoutedSurface surface in Inventory().Where(ChangesState))
        {
            using HttpResponseMessage response = await asking(surface, client);

            asked++;

            if (judging(surface, response.StatusCode) is { } complaint)
            {
                wrong.Add(complaint);
            }
        }

        Assert.Empty(wrong);
        Assert.True(
            asked >= TheStateChangingSurfacesThisRepositoryHadWhenTheSweepWasWritten,
            $"the sweep asked {asked} surfaces, which is fewer than it was written against");
    }

    private static bool ChangesState(RoutedSurface surface)
        => !surface.OpenToTheFrame && EndpointRules.GuardsRequiredBy(surface.Method, carriesABody: false).Count > 0;

    private static async Task<HttpResponseMessage> SendingAsync(
        HttpClient client,
        RoutedSurface surface,
        string? origin,
        HttpContent? content)
    {
        using var asking = new HttpRequestMessage(
            new HttpMethod(surface.Method),
            new Uri(RouteInventory.SamplePath(surface.Pattern), UriKind.Relative))
        {
            Content = content,
        };

        if (origin is not null)
        {
            asking.Headers.TryAddWithoutValidation(HeaderNames.Origin, origin);
        }

        return await client.SendAsync(asking, HttpCompletionOption.ResponseHeadersRead);
    }

    private static string Here(HttpClient client) => client.BaseAddress!.GetLeftPart(UriPartial.Authority);

    private static HttpContent? BodyOrdinarilySentTo(RoutedSurface surface)
        => HttpMethods.IsDelete(surface.Method) ? null : Json();

    private static StringContent Json() => new("{}", System.Text.Encoding.UTF8, "application/json");

    private static StringContent Form() => new("anything=1", System.Text.Encoding.UTF8, "application/x-www-form-urlencoded");

    private IReadOnlyList<RoutedSurface> Inventory() => RouteInventory.Of(factory);

    private static async Task<HttpResponseMessage> SendingAsync(
        HttpClient client,
        string method,
        string path,
        HttpContent content)
    {
        using var asking = new HttpRequestMessage(new HttpMethod(method), new Uri(path, UriKind.Relative))
        {
            Content = content,
        };

        return await client.SendAsync(asking);
    }

    private static async Task<bool> SucceededAsync(HttpResponseMessage response)
    {
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

        return body.RootElement.GetProperty("status").GetBoolean();
    }
}
