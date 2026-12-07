using System.Net;
using System.Text.Json;

using Carina.Api.Services;
using Carina.Api.Tests.Support;
using Carina.Domain.Auth;
using Carina.TestSupport;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Carina.Api.Tests.Feature.Auth;

[Trait("Category", "Feature")]
public sealed class PutOidcConfigActionTests
{
    [Fact]
    public async Task SavingAProviderChecksTheDiscoveryDocumentAnswersBeforeAnythingIsKept()
    {
        await using OidcProbe probe = OidcProbe.OverHttp();
        probe.Idp.Reachable = false;

        using HttpResponseMessage saved = await probe.SaveConfigAsync(new
        {
            discoveryUrl = MockIdentityProvider.DiscoveryUrl,
            clientId = "carina",
            clientSecret = OidcProbe.Secret,
        });

        Assert.Equal(HttpStatusCode.BadRequest, saved.StatusCode);
        Assert.Equal("providerUnreachable", await RefusalAsync(saved));
        Assert.Null(probe.Settings.Settings);
        Assert.Equal(0, probe.Settings.Saves);
    }

    [Fact]
    public async Task AProviderThatAnswersIsKeptAlongWithWhoItLetsThrough()
    {
        await using OidcProbe probe = OidcProbe.OverHttp();

        JsonElement config = await SaveAsync(probe, new
        {
            discoveryUrl = MockIdentityProvider.DiscoveryUrl,
            clientId = "carina",
            clientSecret = OidcProbe.Secret,
            allowedGroups = new[] { "operators" },
            allowedHostedDomains = new[] { "example.test" },
        });

        Assert.True(config.GetProperty("configured").GetBoolean());
        Assert.False(config.GetProperty("admitsEveryone").GetBoolean());
        Assert.Equal(["operators"], Strings(config, "allowedGroups"));
        Assert.Equal(["example.test"], Strings(config, "allowedHostedDomains"));
        Assert.Equal(OnTheWire(OidcReach.Reachable), config.GetProperty("reach").GetString());
    }

    [Fact]
    public async Task SavingTheFormAgainWithoutTheSecretKeepsTheSecretAlreadyHeld()
    {
        await using OidcProbe probe = OidcProbe.OverHttp();

        await SaveAsync(probe, new
        {
            discoveryUrl = MockIdentityProvider.DiscoveryUrl,
            clientId = "carina",
            clientSecret = OidcProbe.Secret,
        });

        JsonElement again = await SaveAsync(probe, new
        {
            discoveryUrl = MockIdentityProvider.DiscoveryUrl,
            clientId = "carina-renamed",
        });

        Assert.True(again.GetProperty("secretHeld").GetBoolean());
        Assert.Equal(new ClientSecret(OidcProbe.Secret), probe.Settings.Settings!.ClientSecret);
        Assert.Equal("carina-renamed", probe.Settings.Settings.ClientId);
    }

    [Fact]
    public async Task AFirstSaveWithoutASecretIsRefusedRatherThanHalfKept()
    {
        await using OidcProbe probe = OidcProbe.OverHttp();

        using HttpResponseMessage saved = await probe.SaveConfigAsync(new
        {
            discoveryUrl = MockIdentityProvider.DiscoveryUrl,
            clientId = "carina",
        });

        Assert.Equal(HttpStatusCode.BadRequest, saved.StatusCode);
        Assert.Equal("secretRequired", await RefusalAsync(saved));
        Assert.Contains(
            OidcConfigService.AFirstSaveCarriesItsSecret,
            await saved.Content.ReadAsStringAsync(),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task SavingWithoutASecretWhileTheSecretIsLostIsRefusedAsLost()
    {
        await using OidcProbe probe = OidcProbe.OverHttp().WithTheSecretLost();

        using HttpResponseMessage saved = await probe.SaveConfigAsync(new
        {
            discoveryUrl = MockIdentityProvider.DiscoveryUrl,
            clientId = "carina",
        });

        Assert.Equal(HttpStatusCode.BadRequest, saved.StatusCode);
        Assert.Equal("secretLost", await RefusalAsync(saved));
        Assert.Equal(0, probe.Settings.Saves);
    }

    [Fact]
    public async Task EnteringTheSecretAgainAfterItWasLostPutsTheProviderBackInUse()
    {
        await using OidcProbe probe = OidcProbe.OverHttp().WithTheSecretLost();

        JsonElement config = await SaveAsync(probe, new
        {
            discoveryUrl = MockIdentityProvider.DiscoveryUrl,
            clientId = "carina",
            clientSecret = OidcProbe.Secret,
        });

        Assert.True(config.GetProperty("configured").GetBoolean());
        Assert.True(config.GetProperty("secretHeld").GetBoolean());
        Assert.False(config.GetProperty("secretLost").GetBoolean());
    }

    [Fact]
    public async Task ADiscoveryUrlThatIsNotAnHttpsUrlIsRefusedBeforeAnythingIsFetched()
    {
        await using OidcProbe probe = OidcProbe.OverHttp();

        using HttpResponseMessage saved = await probe.SaveConfigAsync(new
        {
            discoveryUrl = "http://login.example.test/.well-known/openid-configuration",
            clientId = "carina",
            clientSecret = OidcProbe.Secret,
        });

        Assert.Equal(HttpStatusCode.BadRequest, saved.StatusCode);
        Assert.Equal("discoveryUrlInvalid", await RefusalAsync(saved));
        Assert.Empty(probe.Idp.Visits);
    }

    [Fact]
    public async Task AClientIdTooLongToKeepIsRefusedAsAClientIdThatCannotBeKept()
    {
        await using OidcProbe probe = OidcProbe.OverHttp();

        using HttpResponseMessage saved = await probe.SaveConfigAsync(new
        {
            discoveryUrl = MockIdentityProvider.DiscoveryUrl,
            clientId = new string('c', OidcSettings.LongestClientId + 1),
            clientSecret = OidcProbe.Secret,
        });

        Assert.Equal(HttpStatusCode.BadRequest, saved.StatusCode);
        Assert.Equal("clientIdInvalid", await RefusalAsync(saved));
        Assert.Null(probe.Settings.Settings);
    }

    [Fact]
    public async Task ARestrictionCarryingAControlCharacterIsRefusedAsARestrictionThatCannotBeKept()
    {
        await using OidcProbe probe = OidcProbe.OverHttp();

        using HttpResponseMessage saved = await probe.SaveConfigAsync(new
        {
            discoveryUrl = MockIdentityProvider.DiscoveryUrl,
            clientId = "carina",
            clientSecret = OidcProbe.Secret,
            allowedGroups = new[] { "opera\u0007tors" },
        });

        Assert.Equal(HttpStatusCode.BadRequest, saved.StatusCode);
        Assert.Equal("restrictionInvalid", await RefusalAsync(saved));
        Assert.Null(probe.Settings.Settings);
    }

    [Fact]
    public async Task ClearingTheFormWithARestrictionThatCannotBeKeptIsRefusedRatherThanFailing()
    {
        await using OidcProbe probe = OidcProbe.OverHttp();

        using HttpResponseMessage saved = await probe.SaveConfigAsync(new
        {
            discoveryUrl = string.Empty,
            clientId = string.Empty,
            allowedHostedDomains = new[] { "example\u0007test" },
        });

        Assert.Equal(HttpStatusCode.BadRequest, saved.StatusCode);
        Assert.Equal("restrictionInvalid", await RefusalAsync(saved));
    }

    [Fact]
    public async Task ClearingTheFormLeavesTheInstallationOnItsLocalAccount()
    {
        await using OidcProbe probe = OidcProbe.OverHttp().Configured(allowedGroups: ["operators"]);

        JsonElement cleared = await SaveAsync(probe, new { discoveryUrl = string.Empty, clientId = string.Empty });

        Assert.False(cleared.GetProperty("configured").GetBoolean());
        Assert.False(cleared.GetProperty("secretHeld").GetBoolean());
        Assert.Equal(OnTheWire(OidcReach.NotConfigured), cleared.GetProperty("reach").GetString());
    }

    [Fact]
    public async Task ASaveIsWrittenDownWithTheDiscoveryUrlAndWhetherTheSecretWasReplacedOrKeptAndNeverTheSecret()
    {
        RecordedStartup log = new();
        await using OidcProbe probe = OidcProbe.OverHttp(services => services.AddSingleton<ILoggerProvider>(log));

        await SaveAsync(probe, new
        {
            discoveryUrl = MockIdentityProvider.DiscoveryUrl,
            clientId = "carina",
            clientSecret = OidcProbe.Secret,
        });
        await SaveAsync(probe, new
        {
            discoveryUrl = MockIdentityProvider.DiscoveryUrl,
            clientId = "carina-renamed",
        });

        IReadOnlyList<SaidLine> said = log.By<OidcConfigService>();

        Assert.Equal(
            [
                (LogLevel.Information, $"The identity provider settings were saved: discovery URL {MockIdentityProvider.DiscoveryUrl}, client secret replaced.", string.Empty),
                (LogLevel.Information, $"The identity provider settings were saved: discovery URL {MockIdentityProvider.DiscoveryUrl}, client secret kept.", string.Empty),
            ],
            said.Select(line => (line.Level, line.Text, line.Thrown)));
        Assert.Equal(
            [(MockIdentityProvider.DiscoveryUrl, "replaced"), (MockIdentityProvider.DiscoveryUrl, "kept")],
            said.Select(line => (line.Only("DiscoveryUrl"), line.Only("Secret"))));
        Assert.DoesNotContain(
            log.Everything,
            line => line.Text.Contains(OidcProbe.Secret, StringComparison.Ordinal)
                    || line.Values.Any(held => held.Value?.ToString()?.Contains(OidcProbe.Secret, StringComparison.Ordinal) is true));
    }

    [Fact]
    public async Task ClearingTheFormIsWrittenDownAsCleared()
    {
        RecordedStartup log = new();
        await using OidcProbe probe = OidcProbe
            .OverHttp(services => services.AddSingleton<ILoggerProvider>(log))
            .Configured();

        await SaveAsync(probe, new { discoveryUrl = string.Empty, clientId = string.Empty });

        SaidLine said = Assert.Single(log.By<OidcConfigService>());

        Assert.Equal(
            (LogLevel.Information, "The identity provider settings were cleared.", string.Empty),
            (said.Level, said.Text, said.Thrown));
    }

    [Fact]
    public async Task ASaveRefusedBecauseTheProviderDidNotAnswerIsAWarningThatCarriesTheCauseAndIsNotWrittenDownAsSaved()
    {
        RecordedStartup log = new();
        await using OidcProbe probe = OidcProbe.OverHttp(services => services.AddSingleton<ILoggerProvider>(log));
        probe.Idp.Reachable = false;

        using HttpResponseMessage saved = await probe.SaveConfigAsync(new
        {
            discoveryUrl = MockIdentityProvider.DiscoveryUrl,
            clientId = "carina",
            clientSecret = OidcProbe.Secret,
        });

        Assert.Equal(HttpStatusCode.BadRequest, saved.StatusCode);

        SaidLine said = Assert.Single(log.By<OidcConfigService>());

        Assert.Equal(
            (LogLevel.Warning, $"The identity provider settings were not saved: the discovery document at {MockIdentityProvider.DiscoveryUrl} could not be read: discovery document could not be reached."),
            (said.Level, said.Text));
        Assert.Equal(
            (MockIdentityProvider.DiscoveryUrl, "discovery document could not be reached"),
            (said.Only("DiscoveryUrl"), said.Only("Cause")));
        Assert.Contains("HttpRequestException: The identity provider is out of reach.", said.Thrown, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ASaveRefusedBeforeTheProviderIsAskedSaysNothing()
    {
        RecordedStartup log = new();
        await using OidcProbe probe = OidcProbe.OverHttp(services => services.AddSingleton<ILoggerProvider>(log));

        using HttpResponseMessage saved = await probe.SaveConfigAsync(new
        {
            discoveryUrl = MockIdentityProvider.DiscoveryUrl,
            clientId = "carina",
        });

        Assert.Equal(HttpStatusCode.BadRequest, saved.StatusCode);
        Assert.Empty(log.By<OidcConfigService>());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ADiscoveryUrlThatCarriesANameAPasswordAndAQueryIsWrittenDownWithoutThem(bool reachable)
    {
        const string carried = "https://a-made-up-name:a-made-up-password@login.example.test/.well-known/openid-configuration?key=a-made-up-key#a-made-up-fragment";
        RecordedStartup log = new();
        await using OidcProbe probe = OidcProbe.OverHttp(services => services.AddSingleton<ILoggerProvider>(log));
        probe.Idp.Reachable = reachable;

        using HttpResponseMessage saved = await probe.SaveConfigAsync(new
        {
            discoveryUrl = carried,
            clientId = "carina",
            clientSecret = OidcProbe.Secret,
        });

        Assert.Equal(reachable ? HttpStatusCode.OK : HttpStatusCode.BadRequest, saved.StatusCode);

        SaidLine said = Assert.Single(log.By<OidcConfigService>());

        Assert.Equal(reachable ? LogLevel.Information : LogLevel.Warning, said.Level);
        Assert.Equal(MockIdentityProvider.DiscoveryUrl, said.Only("DiscoveryUrl"));
        Assert.DoesNotContain(log.Everything, line => Carries(line, "a-made-up-name"));
        Assert.DoesNotContain(log.Everything, line => Carries(line, "a-made-up-password"));
        Assert.DoesNotContain(log.Everything, line => Carries(line, "a-made-up-key"));
        Assert.DoesNotContain(log.Everything, line => Carries(line, "a-made-up-fragment"));
    }

    private static bool Carries(SaidLine line, string what)
        => line.Text.Contains(what, StringComparison.Ordinal)
           || line.Thrown.Contains(what, StringComparison.Ordinal)
           || line.Values.Any(held => held.Value?.ToString()?.Contains(what, StringComparison.Ordinal) is true);

    private static async Task<string?> RefusalAsync(HttpResponseMessage refused)
    {
        using JsonDocument body = JsonDocument.Parse(await refused.Content.ReadAsStringAsync());

        return body.RootElement.GetProperty("data").GetProperty("refusal").GetString();
    }

    private static string OnTheWire(OidcReach reach)
        => JsonNamingPolicy.CamelCase.ConvertName(reach.ToString());

    private static string[] Strings(JsonElement element, string name)
        => [.. element.GetProperty(name).EnumerateArray().Select(entry => entry.GetString()!)];

    private static async Task<JsonElement> SaveAsync(OidcProbe probe, object body)
    {
        using HttpResponseMessage saved = await probe.SaveConfigAsync(body);

        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);

        return JsonDocument.Parse(await saved.Content.ReadAsStringAsync()).RootElement.GetProperty("data").Clone();
    }
}
