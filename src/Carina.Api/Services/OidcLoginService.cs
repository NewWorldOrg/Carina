using Carina.Api.Authentication;
using Carina.Api.Common;
using Carina.Domain.Auth;

namespace Carina.Api.Services;

public sealed class OidcLoginService(
    IOidcSettingsRepository settings,
    IOidcDirectory directory,
    IOidcGateway gateway,
    IPendingOidcLoginStore handshakes,
    IAuthSessionRepository sessions,
    PublicOrigin origin,
    OidcLoginPolicy policy,
    SessionPolicy sessionPolicy,
    TimeProvider clock)
{
    public const string TheSameRefusalForEveryFailedSignIn =
        "Signing in through the identity provider did not work.";

    public const string Scope = "openid profile email";

    public async Task<ServiceResult<OidcStart>> StartAsync(
        OidcStartAttempt attempt,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(attempt);

        OidcSettings? held = await settings.FindAsync(cancellationToken);

        if (held?.IsConfigured is not true)
        {
            return Refused(OidcRefusal.NoIdentityProviderIsConfigured);
        }

        OidcAnswer<OidcEndpoints> reached = await directory.ForAsync(held, cancellationToken);

        if (reached.Value is not { } endpoints)
        {
            return Refused(OidcRefusal.TheIdentityProviderIsOutOfReach, reached.Fault);
        }

        string mark = Unguessable.IsOne(attempt.BrowserMark) ? attempt.BrowserMark! : Unguessable.Issue();
        PendingOidcLogin pending = PendingOidcLogin.Begin(
            mark,
            LoginRedirect.Within(attempt.ReturnTo),
            clock.GetUtcNow().UtcDateTime);

        handshakes.Hold(pending);

        return ServiceResult<OidcStart>.Success(
            OidcStart.Opened(
                AuthorizeUri(endpoints, held.ClientId!, origin.RedirectUriFor(attempt.ArrivedAt).Value, pending),
                mark,
                policy.HandshakeLifetime));
    }

    public async Task<ServiceResult<OidcArrival>> CompleteAsync(
        OidcArrivalAttempt attempt,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(attempt);

        OidcSettings? held = await settings.FindAsync(cancellationToken);

        if (held?.IsConfigured is not true)
        {
            return TurnedAway(OidcRefusal.NoIdentityProviderIsConfigured);
        }

        if (attempt.State is not { Length: > 0 } state || handshakes.Take(state) is not { } pending)
        {
            return TurnedAway(OidcRefusal.NoHandshakeAnsweredToThatState);
        }

        DateTime now = clock.GetUtcNow().UtcDateTime;

        if (!pending.BelongsTo(attempt.BrowserMark))
        {
            return TurnedAway(OidcRefusal.TheHandshakeBelongsToAnotherBrowser);
        }

        if (pending.HasLapsed(now, policy))
        {
            return TurnedAway(OidcRefusal.TheHandshakeLapsed, pending);
        }

        if (attempt.Code is not { Length: > 0 } code)
        {
            return TurnedAway(OidcRefusal.TheCodeWasRefused, pending);
        }

        OidcAnswer<OidcEndpoints> reached = await directory.ForAsync(held, cancellationToken);

        if (reached.Value is not { } endpoints)
        {
            return TurnedAway(OidcRefusal.TheIdentityProviderIsOutOfReach, pending, reached.Fault);
        }

        OidcAnswer<string> exchanged = await gateway.ExchangeAsync(
            endpoints,
            new OidcCodeExchange(
                held.ClientId!,
                held.ClientSecret!,
                code,
                origin.RedirectUriFor(attempt.ArrivedAt).Value,
                pending.Pkce.Verifier),
            cancellationToken);

        if (exchanged.Value is not { } idToken)
        {
            return TurnedAway(OidcRefusal.TheCodeWasRefused, pending, exchanged.Fault);
        }

        OidcAnswer<OidcClaims> read = await gateway.ReadAsync(endpoints, idToken, cancellationToken);

        if (read.Value is not { } claims)
        {
            return TurnedAway(OidcRefusal.TheIdTokenDidNotVerify, pending, read.Fault);
        }

        OidcRefusal answered = new IdTokenExpectation(endpoints.Issuer, held.ClientId!, pending.Nonce)
            .Refuses(claims, now, policy.ClockSkew);

        if (answered is not OidcRefusal.None)
        {
            return TurnedAway(answered, pending);
        }

        OidcRefusal allowed = held.Restriction.Refuses(claims);

        if (allowed is not OidcRefusal.None)
        {
            return TurnedAway(allowed, pending);
        }

        SessionId cookie = SessionId.Issue();
        AuthSession session = AuthSession.Start(
            cookie,
            new Subject(claims.Subject),
            claims.DisplayName,
            AuthMethod.Oidc,
            attempt.DeviceLabel,
            now);

        await sessions.SaveAsync(session, cancellationToken);

        return ServiceResult<OidcArrival>.Success(
            OidcArrival.Opened(cookie, session, pending.ReturnPath, sessionPolicy.AbsoluteLifetime));
    }

    private static Uri AuthorizeUri(
        OidcEndpoints endpoints,
        string clientId,
        string redirectUri,
        PendingOidcLogin pending)
    {
        var asked = new List<KeyValuePair<string, string>>
        {
            new("response_type", "code"),
            new("client_id", clientId),
            new("redirect_uri", redirectUri),
            new("scope", Scope),
            new("state", pending.State),
            new("nonce", pending.Nonce),
            new("code_challenge", pending.Pkce.Challenge),
            new("code_challenge_method", PkceChallenge.Method),
        };

        string query = string.Join(
            '&',
            asked.Select(pair => $"{Uri.EscapeDataString(pair.Key)}={Uri.EscapeDataString(pair.Value)}"));
        string separator = string.IsNullOrEmpty(endpoints.Authorization.Query) ? "?" : "&";

        return new Uri($"{endpoints.Authorization}{separator}{query}");
    }

    private static ServiceResult<OidcStart> Refused(OidcRefusal refusal, OidcFault? fault = null)
        => ServiceResult<OidcStart>.Success(OidcStart.Refused(refusal, fault));

    private ServiceResult<OidcArrival> TurnedAway(
        OidcRefusal refusal,
        PendingOidcLogin? begunByThisBrowser = null,
        OidcFault? fault = null)
        => ServiceResult<OidcArrival>.Success(
            OidcArrival.Refused(
                refusal,
                fault,
                begunByThisBrowser?.ReturnPath ?? LoginRedirect.Home,
                sessionPolicy.AbsoluteLifetime));
}
