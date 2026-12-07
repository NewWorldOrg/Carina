using Carina.Api.Authentication;
using Carina.Domain.Auth;

namespace Carina.Api.Services;

public sealed record OidcStartAttempt(string? BrowserMark, string? ReturnTo, string ArrivedAt);

public sealed record OidcStart(
    Uri? Authorize,
    string? BrowserMark,
    TimeSpan MarkLifetime,
    OidcRefusal Refusal,
    OidcFault? Fault)
{
    public string Reason => OidcReason.Of(Refusal, Fault);

    public static OidcStart Opened(Uri authorize, string browserMark, TimeSpan markLifetime)
        => new(authorize, browserMark, markLifetime, OidcRefusal.None, null);

    public static OidcStart Refused(OidcRefusal refusal, OidcFault? fault)
        => new(null, null, TimeSpan.Zero, refusal, fault);
}

public sealed record OidcArrivalAttempt(
    string? State,
    string? Code,
    string? BrowserMark,
    string ArrivedAt,
    string DeviceLabel);

public sealed record OidcArrival(
    SessionId? Cookie,
    AuthSession? Session,
    OidcRefusal Refusal,
    OidcFault? Fault,
    string ReturnPath,
    TimeSpan SessionLifetime)
{
    public string Reason => OidcReason.Of(Refusal, Fault);

    public static OidcArrival Opened(SessionId cookie, AuthSession session, string returnPath, TimeSpan lifetime)
        => new(cookie, session, OidcRefusal.None, null, returnPath, lifetime);

    public static OidcArrival Refused(OidcRefusal refusal, OidcFault? fault, string returnPath, TimeSpan lifetime)
        => new(null, null, refusal, fault, returnPath, lifetime);
}

public static class OidcReason
{
    public static string Of(OidcRefusal refusal, OidcFault? fault)
        => fault is null ? refusal.ToString() : $"{refusal}: {fault.Said}";
}

public sealed record OidcConfigChange(
    string? DiscoveryUrl,
    string? ClientId,
    string? ClientSecret,
    IReadOnlyList<string>? AllowedGroups,
    IReadOnlyList<string>? AllowedHostedDomains);

public enum OidcConfigRefusal
{
    SecretRequired = 1,

    DiscoveryUrlInvalid = 2,

    ClientIdInvalid = 3,

    RestrictionInvalid = 4,

    ProviderUnreachable = 5,

    SecretLost = 6,
}

public sealed record OidcConfigView(
    bool Configured,
    string? DiscoveryUrl,
    string? ClientId,
    bool SecretHeld,
    bool SecretLost,
    IReadOnlyList<string> AllowedGroups,
    IReadOnlyList<string> AllowedHostedDomains,
    bool AdmitsEveryone,
    OidcReach Reach,
    string RedirectUri,
    bool RedirectUriGuessed)
{
    public static OidcConfigView Of(OidcSettings settings, OidcReach reach, PublicRedirectUri redirect)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(redirect);

        return new OidcConfigView(
            settings.IsConfigured,
            settings.DiscoveryUrl,
            settings.ClientId,
            settings.ClientSecret is not null,
            settings.SecretLost,
            settings.AllowedGroups,
            settings.AllowedHostedDomains,
            settings.Restriction.AdmitsEveryone,
            reach,
            redirect.Value,
            redirect.Guessed);
    }
}

public sealed record SignInOptionsView(bool IdentityProvider, string? ProviderName, OidcReach Reach)
{
    public static SignInOptionsView Of(OidcSettings settings, OidcReach reach)
    {
        ArgumentNullException.ThrowIfNull(settings);

        return settings.IsConfigured
            ? new SignInOptionsView(true, settings.ProviderName, reach)
            : new SignInOptionsView(false, null, OidcReach.NotConfigured);
    }
}

public sealed record HealthView(string Status, IReadOnlyList<string> Degraded)
{
    public const string Alive = "ok";

    public const string TheIdentityProvider = "oidc";

    public static HealthView Of(OidcReach reach)
        => new(Alive, reach is OidcReach.OutOfReach ? [TheIdentityProvider] : []);
}
