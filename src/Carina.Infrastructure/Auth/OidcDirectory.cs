using Carina.Domain.Auth;

namespace Carina.Infrastructure.Auth;

public sealed class OidcDirectoryCache
{
    private readonly Lock gate = new();

    private string? discoveryUrl;

    private OidcEndpoints? endpoints;

    private DateTime fetchedAt;

    public OidcEndpoints? Fresh(string discoveryUrl, DateTime now, TimeSpan lifetime)
    {
        lock (gate)
        {
            return endpoints is not null
                   && string.Equals(this.discoveryUrl, discoveryUrl, StringComparison.Ordinal)
                   && now < fetchedAt + lifetime
                ? endpoints
                : null;
        }
    }

    public void Hold(string discoveryUrl, OidcEndpoints endpoints, DateTime at)
    {
        lock (gate)
        {
            this.discoveryUrl = discoveryUrl;
            this.endpoints = endpoints;
            fetchedAt = at;
        }
    }

    public void Forget()
    {
        lock (gate)
        {
            discoveryUrl = null;
            endpoints = null;
        }
    }
}

public sealed class OidcDirectory(
    IOidcGateway gateway,
    OidcDirectoryCache cache,
    IOidcReachability reachability,
    OidcLoginPolicy policy,
    TimeProvider clock) : IOidcDirectory
{
    public const string NothingIsConfigured = "no identity provider is configured";

    public async Task<OidcAnswer<OidcEndpoints>> ForAsync(OidcSettings settings, CancellationToken cancellationToken)
    {
        if (settings?.IsConfigured is not true)
        {
            return Forgotten();
        }

        OidcEndpoints? held = cache.Fresh(
            settings.DiscoveryUrl!,
            clock.GetUtcNow().UtcDateTime,
            policy.DirectoryLifetime);

        return held is null ? await ProbeAsync(settings, cancellationToken) : OidcAnswer<OidcEndpoints>.Of(held);
    }

    public async Task<OidcAnswer<OidcEndpoints>> ProbeAsync(OidcSettings settings, CancellationToken cancellationToken)
    {
        if (settings?.IsConfigured is not true)
        {
            return Forgotten();
        }

        OidcAnswer<OidcEndpoints> asked = await gateway.ReachAsync(settings.DiscoveryUrl!, cancellationToken);

        if (asked.Value is not { } reached)
        {
            reachability.Record(OidcReach.OutOfReach);

            return asked;
        }

        cache.Hold(settings.DiscoveryUrl!, reached, clock.GetUtcNow().UtcDateTime);
        reachability.Record(OidcReach.Reachable);

        return asked;
    }

    private OidcAnswer<OidcEndpoints> Forgotten()
    {
        cache.Forget();
        reachability.Record(OidcReach.NotConfigured);

        return OidcAnswer<OidcEndpoints>.Failed(NothingIsConfigured);
    }
}
