namespace Carina.Domain.Auth;

public sealed record OidcCodeExchange(
    string ClientId,
    ClientSecret ClientSecret,
    string Code,
    string RedirectUri,
    string CodeVerifier);

public interface IOidcGateway
{
    Task<OidcAnswer<OidcEndpoints>> ReachAsync(string discoveryUrl, CancellationToken cancellationToken);

    Task<OidcAnswer<string>> ExchangeAsync(
        OidcEndpoints endpoints,
        OidcCodeExchange exchange,
        CancellationToken cancellationToken);

    Task<OidcAnswer<OidcClaims>> ReadAsync(
        OidcEndpoints endpoints,
        string idToken,
        CancellationToken cancellationToken);
}
