using System.Text.Json;

using Carina.Domain.Auth;

namespace Carina.Infrastructure.Auth;

public sealed class OidcGateway(HttpClient client) : IOidcGateway
{
    public const string GrantType = "authorization_code";

    public const int LongestWordOfTheProvider = 40;

    private const string DiscoveryDocument = "discovery document";

    private const string TokenEndpoint = "token endpoint";

    private const string SigningKeys = "signing keys";

    public async Task<OidcAnswer<OidcEndpoints>> ReachAsync(string discoveryUrl, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(discoveryUrl);

        OidcAnswer<JsonDocument> fetched = await FetchAsync(new Uri(discoveryUrl), DiscoveryDocument, cancellationToken);

        if (fetched.Value is not { } document)
        {
            return OidcAnswer<OidcEndpoints>.Failed(fetched.Fault!);
        }

        using (document)
        {
            return EndpointsIn(document.RootElement);
        }
    }

    public async Task<OidcAnswer<string>> ExchangeAsync(
        OidcEndpoints endpoints,
        OidcCodeExchange exchange,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        ArgumentNullException.ThrowIfNull(exchange);

        using FormUrlEncodedContent body = new(
        [
            new KeyValuePair<string, string>("grant_type", GrantType),
            new KeyValuePair<string, string>("code", exchange.Code),
            new KeyValuePair<string, string>("redirect_uri", exchange.RedirectUri),
            new KeyValuePair<string, string>("client_id", exchange.ClientId),
            new KeyValuePair<string, string>("client_secret", exchange.ClientSecret.Value),
            new KeyValuePair<string, string>("code_verifier", exchange.CodeVerifier),
        ]);

        try
        {
            using HttpResponseMessage response = await client.PostAsync(endpoints.Token, body, cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                return OidcAnswer<string>.Failed(await RefusalOfAsync(response, cancellationToken));
            }

            using JsonDocument document = await JsonDocument.ParseAsync(
                await response.Content.ReadAsStreamAsync(cancellationToken),
                cancellationToken: cancellationToken);

            return document.RootElement.ValueKind is JsonValueKind.Object
                   && Text(document.RootElement, "id_token") is { } idToken
                ? OidcAnswer<string>.Of(idToken)
                : OidcAnswer<string>.Failed($"{TokenEndpoint} answered without an id token");
        }
        catch (HttpRequestException unreachable)
        {
            return OidcAnswer<string>.Failed(OutOfReach(TokenEndpoint), unreachable);
        }
        catch (JsonException unreadable)
        {
            return OidcAnswer<string>.Failed(NotJson(TokenEndpoint), unreadable);
        }
        catch (TaskCanceledException late) when (!cancellationToken.IsCancellationRequested)
        {
            return OidcAnswer<string>.Failed(Late(TokenEndpoint), late);
        }
    }

    public async Task<OidcAnswer<OidcClaims>> ReadAsync(
        OidcEndpoints endpoints,
        string idToken,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        if (SignedToken.Read(idToken) is not { } token)
        {
            return OidcAnswer<OidcClaims>.Failed("the id token could not be read as a signed token");
        }

        OidcAnswer<JsonDocument> fetched = await FetchAsync(endpoints.Jwks, SigningKeys, cancellationToken);

        if (fetched.Value is not { } jwks)
        {
            return OidcAnswer<OidcClaims>.Failed(fetched.Fault!);
        }

        using (jwks)
        {
            return ClaimsOf(token, jwks.RootElement);
        }
    }

    private static OidcAnswer<OidcEndpoints> EndpointsIn(JsonElement document)
    {
        if (document.ValueKind is not JsonValueKind.Object)
        {
            return OidcAnswer<OidcEndpoints>.Failed($"{DiscoveryDocument} was not a JSON object");
        }

        try
        {
            return OidcAnswer<OidcEndpoints>.Of(OidcEndpoints.Of(
                Text(document, "issuer") ?? string.Empty,
                Text(document, "authorization_endpoint") ?? string.Empty,
                Text(document, "token_endpoint") ?? string.Empty,
                Text(document, "jwks_uri") ?? string.Empty));
        }
        catch (ArgumentException unusable)
        {
            return OidcAnswer<OidcEndpoints>.Failed($"{DiscoveryDocument} names an endpoint that cannot be used", unusable);
        }
    }

    private static OidcAnswer<OidcClaims> ClaimsOf(SignedToken token, JsonElement jwks)
    {
        if (!Auth.SigningKeys.Verifies(Auth.SigningKeys.Read(jwks), token))
        {
            return OidcAnswer<OidcClaims>.Failed("the id token is not signed by a key the provider publishes");
        }

        return OidcClaimsReader.Read(token.Payload) is { } claims
            ? OidcAnswer<OidcClaims>.Of(claims)
            : OidcAnswer<OidcClaims>.Failed("the id token does not carry the claims a sign-in is judged by");
    }

    private static async Task<string> RefusalOfAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        string answered = Answered(TokenEndpoint, response);

        try
        {
            using JsonDocument document = await JsonDocument.ParseAsync(
                await response.Content.ReadAsStreamAsync(cancellationToken),
                cancellationToken: cancellationToken);

            return document.RootElement.ValueKind is JsonValueKind.Object
                   && Text(document.RootElement, "error") is { Length: > 0 } error
                ? $"{answered} {Word(error)}"
                : answered;
        }
        catch (JsonException)
        {
            return answered;
        }
    }

    private static string Word(string said)
    {
        ReadOnlySpan<char> cut = said.Length > LongestWordOfTheProvider ? said.AsSpan(0, LongestWordOfTheProvider) : said;

        return string.Create(cut.Length, cut, static (word, from) =>
        {
            for (int at = 0; at < from.Length; at++)
            {
                word[at] = char.IsAsciiLetterOrDigit(from[at]) || from[at] is '_' or '-' or '.' ? from[at] : '?';
            }
        });
    }

    private static string Answered(string what, HttpResponseMessage response)
        => $"{what} answered {(int)response.StatusCode}";

    private static string OutOfReach(string what) => $"{what} could not be reached";

    private static string NotJson(string what) => $"{what} was not JSON";

    private static string Late(string what) => $"{what} did not answer in time";

    private static string? Text(JsonElement element, string name)
        => element.TryGetProperty(name, out JsonElement found) && found.ValueKind is JsonValueKind.String
            ? found.GetString()
            : null;

    private async Task<OidcAnswer<JsonDocument>> FetchAsync(Uri address, string what, CancellationToken cancellationToken)
    {
        try
        {
            using HttpResponseMessage response = await client.GetAsync(address, cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                return OidcAnswer<JsonDocument>.Failed(Answered(what, response));
            }

            return OidcAnswer<JsonDocument>.Of(await JsonDocument.ParseAsync(
                await response.Content.ReadAsStreamAsync(cancellationToken),
                cancellationToken: cancellationToken));
        }
        catch (HttpRequestException unreachable)
        {
            return OidcAnswer<JsonDocument>.Failed(OutOfReach(what), unreachable);
        }
        catch (JsonException unreadable)
        {
            return OidcAnswer<JsonDocument>.Failed(NotJson(what), unreadable);
        }
        catch (TaskCanceledException late) when (!cancellationToken.IsCancellationRequested)
        {
            return OidcAnswer<JsonDocument>.Failed(Late(what), late);
        }
    }
}
