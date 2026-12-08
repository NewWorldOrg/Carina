using System.Text.Encodings.Web;

using Carina.Domain.Auth;

using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Carina.Api.Authentication;

public sealed class SessionAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory loggers,
    UrlEncoder encoder,
    IAuthSessionRepository sessions,
    SessionPolicy policy,
    SignInRecord record,
    TimeProvider clock) : AuthenticationHandler<AuthenticationSchemeOptions>(options, loggers, encoder)
{
    public const string SchemeName = "CarinaSession";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (SessionCookie.CarriedBy(Request) is not { } carried)
        {
            return AuthenticateResult.NoResult();
        }

        AuthSession? session = Named(carried) is { } id
            ? await sessions.FindAsync(SessionHandle.Of(id), Context.RequestAborted)
            : null;

        DateTime now = clock.GetUtcNow().UtcDateTime;

        if (session is null || session.StatusAt(now, policy) is not SessionStatus.Active)
        {
            return OpenedNothing(session);
        }

        DateTime usedBefore = session.LastUsedAt;

        if (!session.Touch(now, policy))
        {
            return Opened(session);
        }

        if (!await IsStillThereToBeSavedAsync(session))
        {
            return OpenedNothing(null);
        }

        record.WriteTheSessionWasUsed(Context, session, usedBefore);

        return Opened(session);
    }

    private AuthenticateResult Opened(AuthSession session)
        => AuthenticateResult.Success(
            new AuthenticationTicket(SessionClaims.Principal(session, Scheme.Name), Scheme.Name));

    private AuthenticateResult OpenedNothing(AuthSession? session)
    {
        Response.Cookies.Delete(SessionCookie.Name, SessionCookie.Discarding(Request.IsHttps));
        NeverStored.Mark(Response);
        record.Write(Context, WhyItOpenedNothing(session), session?.Method, session?.DeviceLabel);

        return AuthenticateResult.NoResult();
    }

    private async Task<bool> IsStillThereToBeSavedAsync(AuthSession session)
    {
        try
        {
            await sessions.SaveAsync(session, Context.RequestAborted);

            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            return false;
        }
    }

    private static SignInMoment WhyItOpenedNothing(AuthSession? session)
    {
        if (session is null)
        {
            return SignInMoment.TheSessionCookieNamedNoSession;
        }

        return session.RevokedAt is null
            ? SignInMoment.TheSessionHadExpired
            : SignInMoment.TheSessionHadBeenRevoked;
    }

    private static SessionId? Named(string carried)
    {
        try
        {
            return new SessionId(carried);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }
}
