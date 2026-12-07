namespace Carina.Domain.Auth;

public interface IOidcDirectory
{
    Task<OidcAnswer<OidcEndpoints>> ForAsync(OidcSettings settings, CancellationToken cancellationToken);

    Task<OidcAnswer<OidcEndpoints>> ProbeAsync(OidcSettings settings, CancellationToken cancellationToken);
}
