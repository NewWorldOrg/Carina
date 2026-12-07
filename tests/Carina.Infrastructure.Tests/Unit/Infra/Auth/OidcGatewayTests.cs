using System.Buffers.Text;
using System.Text;
using System.Text.Json;

using Carina.Domain.Auth;
using Carina.Infrastructure.Auth;
using Carina.TestSupport;

namespace Carina.Infrastructure.Tests.Unit.Infra.Auth;

[Trait("Category", "Unit")]
public sealed class OidcGatewayTests
{
    private const string Discovery =
        """{"issuer":"https://login.example.test","authorization_endpoint":"https://login.example.test/authorize","token_endpoint":"https://login.example.test/token","jwks_uri":"https://login.example.test/jwks"}""";

    private static readonly DateTime At = new(2026, 8, 19, 9, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task ADiscoveryDocumentIsReadForTheFourPlacesAndNothingElseIsCarriedAway()
    {
        await using var provider = new Harness();

        OidcEndpoints reached = (await provider.Gateway.ReachAsync(MockIdentityProvider.DiscoveryUrl, default)).Value!;

        Assert.Equal(MockIdentityProvider.Issuer, reached.Issuer);
        Assert.Equal($"{MockIdentityProvider.Issuer}/authorize", reached.Authorization.ToString());
        Assert.Equal($"{MockIdentityProvider.Issuer}/token", reached.Token.ToString());
        Assert.Equal($"{MockIdentityProvider.Issuer}/jwks", reached.Jwks.ToString());
    }

    [Fact]
    public async Task AProviderOutOfReachIsAnAnswerRatherThanAThrow()
    {
        await using var provider = new Harness();
        provider.Idp.Reachable = false;

        Assert.Null((await provider.Gateway.ReachAsync(MockIdentityProvider.DiscoveryUrl, default)).Value);
    }

    [Fact]
    public async Task ADocumentServedFromSomewhereWithNoSuchPathIsNoDocument()
    {
        await using var provider = new Harness();

        Assert.Null((await provider.Gateway.ReachAsync($"{MockIdentityProvider.Issuer}/nothing-here", default)).Value);
    }

    [Fact]
    public async Task ATokenSignedByThePublishedKeyIsReadForEveryClaimTheRulesNeed()
    {
        await using var provider = new Harness();
        OidcEndpoints reached = await provider.ReachedAsync();
        string token = provider.Idp.Forge(new Dictionary<string, object>
        {
            ["iss"] = MockIdentityProvider.Issuer,
            ["aud"] = "carina",
            ["sub"] = "owner",
            ["exp"] = new DateTimeOffset(At).ToUnixTimeSeconds(),
            ["nonce"] = "a-nonce",
            ["groups"] = new[] { "operators" },
            ["hd"] = "example.test",
            ["email"] = "owner@example.test",
            ["name"] = "The Owner",
        });

        OidcClaims claims = (await provider.Gateway.ReadAsync(reached, token, default)).Value!;

        Assert.Equal(MockIdentityProvider.Issuer, claims.Issuer);
        Assert.Equal(["carina"], claims.Audiences);
        Assert.Equal("owner", claims.Subject);
        Assert.Equal(At, claims.ExpiresAt);
        Assert.Equal("a-nonce", claims.Nonce);
        Assert.Equal(["operators"], claims.Groups);
        Assert.Equal("example.test", claims.HostedDomain);
        Assert.Equal("owner@example.test", claims.Email);
        Assert.Equal("The Owner", claims.Name);
        Assert.False(claims.GroupsOverflowed);
    }

    [Fact]
    public async Task BrAu018ATokenNamingNeitherAnEmailNorANameLeavesBothUnsetRatherThanGuessed()
    {
        await using var provider = new Harness();
        OidcEndpoints reached = await provider.ReachedAsync();
        string token = provider.Idp.Forge(new Dictionary<string, object>
        {
            ["iss"] = MockIdentityProvider.Issuer,
            ["aud"] = "carina",
            ["sub"] = "owner",
            ["exp"] = new DateTimeOffset(At).ToUnixTimeSeconds(),
        });

        OidcClaims claims = (await provider.Gateway.ReadAsync(reached, token, default)).Value!;

        Assert.Null(claims.Email);
        Assert.Null(claims.Name);
        Assert.Equal("owner", claims.DisplayName);
    }

    [Fact]
    public async Task ATokenNamingSeveralAudiencesCarriesThemAll()
    {
        await using var provider = new Harness();
        OidcEndpoints reached = await provider.ReachedAsync();
        string token = provider.Idp.Forge(Claims(("aud", new[] { "carina", "somebody-else" })));

        OidcClaims claims = (await provider.Gateway.ReadAsync(reached, token, default)).Value!;

        Assert.Equal(["carina", "somebody-else"], claims.Audiences);
    }

    [Fact]
    public async Task ATokenWhoseGroupsOverflowedSaysSoWithoutTheGroupsThemselves()
    {
        await using var provider = new Harness();
        OidcEndpoints reached = await provider.ReachedAsync();
        string token = provider.Idp.Forge(Claims(
            ("_claim_names", new Dictionary<string, string> { ["groups"] = "src1" })));

        OidcClaims claims = (await provider.Gateway.ReadAsync(reached, token, default)).Value!;

        Assert.True(claims.GroupsOverflowed);
        Assert.Empty(claims.Groups);
    }

    [Fact]
    public async Task ATokenNamingOtherClaimsThatOverflowedIsNotOneWhoseGroupsDid()
    {
        await using var provider = new Harness();
        OidcEndpoints reached = await provider.ReachedAsync();
        string token = provider.Idp.Forge(Claims(
            ("_claim_names", new Dictionary<string, string> { ["roles"] = "src1" })));

        OidcClaims claims = (await provider.Gateway.ReadAsync(reached, token, default)).Value!;

        Assert.False(claims.GroupsOverflowed);
    }

    [Fact]
    public async Task ATokenSignedWithAKeyTheProviderNeverPublishedIsNotRead()
    {
        await using var provider = new Harness();
        OidcEndpoints reached = await provider.ReachedAsync();
        provider.Idp.SignsWithAKeyItNeverPublished = true;

        Assert.Null((await provider.Gateway.ReadAsync(reached, provider.Idp.Forge(Claims()), default)).Value);
    }

    [Fact]
    public async Task ATokenWhosePayloadWasChangedAfterItWasSignedIsNotRead()
    {
        await using var provider = new Harness();
        OidcEndpoints reached = await provider.ReachedAsync();
        string[] parts = provider.Idp.Forge(Claims()).Split('.');
        string tampered = Base64Url.EncodeToString(
            JsonSerializer.SerializeToUtf8Bytes(Claims(("sub", "somebody-else"))));

        Assert.Null((await provider.Gateway.ReadAsync(reached, $"{parts[0]}.{tampered}.{parts[2]}", default)).Value);
    }

    [Fact]
    public async Task ATokenClaimingItNeedsNoSignatureIsNotRead()
    {
        await using var provider = new Harness();
        OidcEndpoints reached = await provider.ReachedAsync();
        string header = Base64Url.EncodeToString(Encoding.UTF8.GetBytes("""{"alg":"none","typ":"JWT"}"""));
        string payload = Base64Url.EncodeToString(JsonSerializer.SerializeToUtf8Bytes(Claims()));

        Assert.Null((await provider.Gateway.ReadAsync(reached, $"{header}.{payload}.x", default)).Value);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-a-token")]
    [InlineData("one.two")]
    [InlineData("one.two.three.four")]
    [InlineData("...")]
    public async Task SomethingThatIsNotATokenAtAllIsNotRead(string token)
    {
        await using var provider = new Harness();
        OidcEndpoints reached = await provider.ReachedAsync();

        Assert.Null((await provider.Gateway.ReadAsync(reached, token, default)).Value);
    }

    [Fact]
    public async Task ATokenMissingTheClaimsTheRulesCompareAgainstIsNotRead()
    {
        await using var provider = new Harness();
        OidcEndpoints reached = await provider.ReachedAsync();
        string token = provider.Idp.Forge(new Dictionary<string, object>
        {
            ["iss"] = MockIdentityProvider.Issuer,
            ["aud"] = "carina",
        });

        Assert.Null((await provider.Gateway.ReadAsync(reached, token, default)).Value);
    }

    [Fact]
    public async Task ACodeIsSpentWithTheVerifierAndTheSecretTheProviderIssued()
    {
        await using var provider = new Harness();
        OidcEndpoints reached = await provider.ReachedAsync();
        PkceChallenge pkce = PkceChallenge.Issue();
        string code = provider.Idp.Authorize(
            Authorize(pkce, "a-nonce"),
            new MockIdentityUser("owner"));

        string idToken = (await provider.Gateway.ExchangeAsync(reached, Spending(code, pkce), default)).Value!;

        Assert.Equal([provider.Idp.ClientSecret], provider.Idp.SecretsOffered);
        Assert.NotNull((await provider.Gateway.ReadAsync(reached, idToken, default)).Value);
    }

    [Fact]
    public async Task ACodeSpentWithSomebodyElsesVerifierBuysNothing()
    {
        await using var provider = new Harness();
        OidcEndpoints reached = await provider.ReachedAsync();
        PkceChallenge pkce = PkceChallenge.Issue();
        string code = provider.Idp.Authorize(Authorize(pkce, "a-nonce"), new MockIdentityUser("owner"));

        Assert.Null((await provider.Gateway.ExchangeAsync(
            reached,
            Spending(code, PkceChallenge.Issue()),
            default)).Value);
    }

    [Fact]
    public async Task ACodeSpentTwiceBuysNothingTheSecondTime()
    {
        await using var provider = new Harness();
        OidcEndpoints reached = await provider.ReachedAsync();
        PkceChallenge pkce = PkceChallenge.Issue();
        string code = provider.Idp.Authorize(Authorize(pkce, "a-nonce"), new MockIdentityUser("owner"));

        Assert.NotNull((await provider.Gateway.ExchangeAsync(reached, Spending(code, pkce), default)).Value);
        Assert.Null((await provider.Gateway.ExchangeAsync(reached, Spending(code, pkce), default)).Value);
    }

    [Fact]
    public async Task ACodeSpentWithTheWrongSecretBuysNothing()
    {
        await using var provider = new Harness();
        OidcEndpoints reached = await provider.ReachedAsync();
        PkceChallenge pkce = PkceChallenge.Issue();
        string code = provider.Idp.Authorize(Authorize(pkce, "a-nonce"), new MockIdentityUser("owner"));

        Assert.Null((await provider.Gateway.ExchangeAsync(
            reached,
            Spending(code, pkce) with { ClientSecret = new ClientSecret("the-wrong-secret") },
            default)).Value);
    }

    [Fact]
    public async Task AProviderOutOfReachIsAnsweredWithWhatWasAskedAndTheFailureItself()
    {
        await using var provider = new Harness();
        provider.Idp.Reachable = false;

        OidcFault fault = (await provider.Gateway.ReachAsync(MockIdentityProvider.DiscoveryUrl, default)).Fault!;

        Assert.Equal("discovery document could not be reached", fault.Said);
        Assert.IsType<HttpRequestException>(fault.Thrown);
    }

    [Fact]
    public async Task ADocumentThatIsNotThereIsAnsweredWithTheStatus()
    {
        await using var provider = new Harness();

        OidcFault fault = (await provider.Gateway.ReachAsync($"{MockIdentityProvider.Issuer}/nothing-here", default)).Fault!;

        Assert.Equal(("discovery document answered 404", null), (fault.Said, fault.Thrown));
    }

    [Fact]
    public async Task ADocumentNamingAnEndpointNotOverHttpsIsAnsweredAsOneThatCannotBeUsed()
    {
        using Answering answering = new(_ => Json(
            """{"issuer":"https://login.example.test","authorization_endpoint":"http://login.example.test/authorize","token_endpoint":"https://login.example.test/token","jwks_uri":"https://login.example.test/jwks"}"""));

        OidcFault fault = (await answering.Gateway.ReachAsync(MockIdentityProvider.DiscoveryUrl, default)).Fault!;

        Assert.Equal("discovery document names an endpoint that cannot be used", fault.Said);
        Assert.IsType<ArgumentException>(fault.Thrown, exactMatch: false);
    }

    [Fact]
    public async Task ADocumentThatIsNotJsonIsAnsweredWithTheFailureToReadIt()
    {
        using Answering answering = new(_ => Json("<html>a sign-in page</html>"));

        OidcFault fault = (await answering.Gateway.ReachAsync(MockIdentityProvider.DiscoveryUrl, default)).Fault!;

        Assert.Equal("discovery document was not JSON", fault.Said);
        Assert.IsType<JsonException>(fault.Thrown, exactMatch: false);
    }

    [Fact]
    public async Task AProviderThatDoesNotAnswerInTimeIsAnsweredAsThat()
    {
        using Answering answering = new(_ => throw new TaskCanceledException("The made-up request timed out."));

        OidcFault fault = (await answering.Gateway.ReachAsync(MockIdentityProvider.DiscoveryUrl, default)).Fault!;

        Assert.Equal("discovery document did not answer in time", fault.Said);
        Assert.IsType<TaskCanceledException>(fault.Thrown);
    }

    [Fact]
    public async Task ACodeSpentWithTheWrongSecretIsAnsweredWithTheStatusAndTheProvidersWord()
    {
        await using var provider = new Harness();
        OidcEndpoints reached = await provider.ReachedAsync();
        PkceChallenge pkce = PkceChallenge.Issue();
        string code = provider.Idp.Authorize(Authorize(pkce, "a-nonce"), new MockIdentityUser("owner"));

        OidcFault fault = (await provider.Gateway.ExchangeAsync(
            reached,
            Spending(code, pkce) with { ClientSecret = new ClientSecret("the-wrong-secret") },
            default)).Fault!;

        Assert.Equal(("token endpoint answered 400 invalid_client", null), (fault.Said, fault.Thrown));
    }

    [Fact]
    public async Task ACodeSpentTwiceIsAnsweredWithTheStatusAndTheProvidersWord()
    {
        await using var provider = new Harness();
        OidcEndpoints reached = await provider.ReachedAsync();
        PkceChallenge pkce = PkceChallenge.Issue();
        string code = provider.Idp.Authorize(Authorize(pkce, "a-nonce"), new MockIdentityUser("owner"));

        await provider.Gateway.ExchangeAsync(reached, Spending(code, pkce), default);
        OidcFault fault = (await provider.Gateway.ExchangeAsync(reached, Spending(code, pkce), default)).Fault!;

        Assert.Equal("token endpoint answered 400 invalid_grant", fault.Said);
    }

    [Theory]
    [InlineData("""{"error":"invalid_client","error_description":"the secret the-client-secret is wrong"}""", "token endpoint answered 401 invalid_client")]
    [InlineData("""{"error":"a word\nwith \u0000 more than a word"}""", "token endpoint answered 401 a?word?with???more?than?a?word")]
    [InlineData("""{"error":"0123456789012345678901234567890123456789-and-on-and-on"}""", "token endpoint answered 401 0123456789012345678901234567890123456789")]
    [InlineData("""{"error":7}""", "token endpoint answered 401")]
    [InlineData("""["invalid_client"]""", "token endpoint answered 401")]
    [InlineData("<html>not for you</html>", "token endpoint answered 401")]
    [InlineData("", "token endpoint answered 401")]
    public async Task ARefusedCodeIsAnsweredWithNothingOfTheBodyButTheProvidersOneWord(string body, string said)
    {
        using Answering answering = new(asked => asked.RequestUri!.AbsolutePath is MockIdentityProvider.TokenPath
            ? Json(body, System.Net.HttpStatusCode.Unauthorized)
            : Json(Discovery));
        OidcEndpoints reached = (await answering.Gateway.ReachAsync(MockIdentityProvider.DiscoveryUrl, default)).Value!;

        OidcFault fault = (await answering.Gateway.ExchangeAsync(reached, Spending("a-code", PkceChallenge.Issue()), default)).Fault!;

        Assert.Equal((said, null), (fault.Said, fault.Thrown));
    }

    [Theory]
    [InlineData("""{"access_token":"an-access-token"}""")]
    [InlineData("""["an-id-token"]""")]
    public async Task ACodeAcceptedWithoutAnIdTokenIsAnsweredAsThat(string body)
    {
        using Answering answering = new(asked => asked.RequestUri!.AbsolutePath is MockIdentityProvider.TokenPath
            ? Json(body)
            : Json(Discovery));
        OidcEndpoints reached = (await answering.Gateway.ReachAsync(MockIdentityProvider.DiscoveryUrl, default)).Value!;

        OidcFault fault = (await answering.Gateway.ExchangeAsync(reached, Spending("a-code", PkceChallenge.Issue()), default)).Fault!;

        Assert.Equal(("token endpoint answered without an id token", null), (fault.Said, fault.Thrown));
    }

    [Fact]
    public async Task ATokenEndpointOutOfReachIsAnsweredWithTheFailureItself()
    {
        await using var provider = new Harness();
        OidcEndpoints reached = await provider.ReachedAsync();
        provider.Idp.Reachable = false;

        OidcFault fault = (await provider.Gateway.ExchangeAsync(reached, Spending("a-code", PkceChallenge.Issue()), default)).Fault!;

        Assert.Equal("token endpoint could not be reached", fault.Said);
        Assert.IsType<HttpRequestException>(fault.Thrown);
    }

    [Fact]
    public async Task ATokenSignedWithAKeyTheProviderNeverPublishedIsAnsweredAsNotSignedByAPublishedKey()
    {
        await using var provider = new Harness();
        OidcEndpoints reached = await provider.ReachedAsync();
        provider.Idp.SignsWithAKeyItNeverPublished = true;

        OidcFault fault = (await provider.Gateway.ReadAsync(reached, provider.Idp.Forge(Claims()), default)).Fault!;

        Assert.Equal(("the id token is not signed by a key the provider publishes", null), (fault.Said, fault.Thrown));
    }

    [Fact]
    public async Task SomethingThatIsNotATokenIsAnsweredAsThatWithoutAskingForTheKeys()
    {
        await using var provider = new Harness();
        OidcEndpoints reached = await provider.ReachedAsync();

        OidcFault fault = (await provider.Gateway.ReadAsync(reached, "not-a-token", default)).Fault!;

        Assert.Equal(("the id token could not be read as a signed token", null), (fault.Said, fault.Thrown));
        Assert.False(provider.Idp.WasVisited(MockIdentityProvider.JwksPath));
    }

    [Fact]
    public async Task KeysThatCannotBeFetchedAreAnsweredWithTheFailureItself()
    {
        await using var provider = new Harness();
        OidcEndpoints reached = await provider.ReachedAsync();
        string token = provider.Idp.Forge(Claims());
        provider.Idp.Reachable = false;

        OidcFault fault = (await provider.Gateway.ReadAsync(reached, token, default)).Fault!;

        Assert.Equal("signing keys could not be reached", fault.Said);
        Assert.IsType<HttpRequestException>(fault.Thrown);
    }

    [Fact]
    public async Task ATokenMissingTheClaimsTheRulesCompareAgainstIsAnsweredAsThat()
    {
        await using var provider = new Harness();
        OidcEndpoints reached = await provider.ReachedAsync();
        Dictionary<string, object> claims = Claims();
        claims.Remove("sub");

        OidcFault fault = (await provider.Gateway.ReadAsync(reached, provider.Idp.Forge(claims), default)).Fault!;

        Assert.Equal(("the id token does not carry the claims a sign-in is judged by", null), (fault.Said, fault.Thrown));
    }

    private static HttpResponseMessage Json(string body, System.Net.HttpStatusCode status = System.Net.HttpStatusCode.OK)
        => new(status)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };

    private static Uri Authorize(PkceChallenge pkce, string nonce)
        => new($"{MockIdentityProvider.Issuer}/authorize?state=a-state&nonce={nonce}"
               + $"&code_challenge={pkce.Challenge}&redirect_uri=https://carina.example/back");

    private static OidcCodeExchange Spending(string code, PkceChallenge pkce)
        => new(
            "carina",
            new ClientSecret("the-client-secret"),
            code,
            "https://carina.example/back",
            pkce.Verifier);

    private static Dictionary<string, object> Claims(params (string Name, object Value)[] extra)
    {
        var claims = new Dictionary<string, object>(StringComparer.Ordinal)
        {
            ["iss"] = MockIdentityProvider.Issuer,
            ["aud"] = "carina",
            ["sub"] = "owner",
            ["exp"] = new DateTimeOffset(At).ToUnixTimeSeconds(),
            ["nonce"] = "a-nonce",
        };

        foreach ((string name, object value) in extra)
        {
            claims[name] = value;
        }

        return claims;
    }

    private sealed class Harness : IAsyncDisposable
    {
        private readonly HttpClient client;

        public Harness()
        {
            client = new HttpClient(Idp);
            Gateway = new OidcGateway(client);
        }

        public MockIdentityProvider Idp { get; } = new();

        public OidcGateway Gateway { get; }

        public async Task<OidcEndpoints> ReachedAsync()
            => (await Gateway.ReachAsync(MockIdentityProvider.DiscoveryUrl, default)).Value!;

        public ValueTask DisposeAsync()
        {
            client.Dispose();
            Idp.Dispose();

            return ValueTask.CompletedTask;
        }
    }

    private sealed class Answering : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> answer;

        private readonly HttpClient client;

        public Answering(Func<HttpRequestMessage, HttpResponseMessage> answer)
        {
            this.answer = answer;
            client = new HttpClient(this);
            Gateway = new OidcGateway(client);
        }

        public OidcGateway Gateway { get; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
            => Task.FromResult(answer(request));

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                client.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
