using Carina.Api.Common;
using Carina.Domain.Auth;

using Microsoft.AspNetCore.Routing;
using Microsoft.Net.Http.Headers;

namespace Carina.Api.Authentication;

public sealed class SignInRecord(ILogger<SignInRecord> logger, TimeProvider clock)
{
    public const string Line =
        "Sign-in {Moment} at {Method} {Route} from {Address}: session cookie {SessionCookie}, handshake cookie {HandshakeCookie}, "
        + "signed in by {SignInMethod} on {Device}, reason {Reason}, fetch site {FetchSite}, agent {UserAgent}.";

    public const string EndingLine =
        "Sign-in {Moment} at {Method} {Route} from {Address}: session cookie {SessionCookie}, handshake cookie {HandshakeCookie}, "
        + "signed in by {SignInMethod} on {Device}, "
        + "ended {Ended} signed in by {EndedSignInMethod} on {EndedDevice}, "
        + "fetch site {FetchSite}, agent {UserAgent}.";

    public const string Carried = "carried";

    public const string Absent = "absent";

    public const string Unsaid = PrintableText.Unsaid;

    public const string NoRoute = RouteShape.NoRoute;

    public const string FetchSite = "Sec-Fetch-Site";

    public const int LongestAgent = 200;

    public const int LongestRoute = 120;

    public const int LongestWord = 20;

    public const int MostAgentsRemembered = 256;

    public const int MostSessionsRemembered = 256;

    public static readonly TimeSpan Quiet = TimeSpan.FromMinutes(1);

    private readonly Dictionary<(SignInMoment Moment, string Agent), DateTime> lastSaid = [];

    private readonly Dictionary<SessionHandle, DateTime> usesTold = [];

    private readonly Lock turn = new();

    public void WriteTheSessionWasUsed(HttpContext context, AuthSession session, DateTime usedBefore)
    {
        ArgumentNullException.ThrowIfNull(session);

        if (!IsTheFirstToMoveIt(session.Handle, usedBefore))
        {
            return;
        }

        Write(context, SignInMoment.TheSessionWasUsed, session.Method, session.DeviceLabel);
    }

    public void Write(
        HttpContext context,
        SignInMoment moment,
        AuthMethod? method = null,
        string? device = null,
        string? reason = null,
        EndedSessions? ended = null,
        Exception? thrown = null)
    {
        ArgumentNullException.ThrowIfNull(context);

        HttpRequest request = context.Request;
        string agent = Plain(request.Headers.UserAgent.ToString(), LongestAgent);

        if (IsSaidOncePerQuiet(moment) && !MaySay(moment, agent))
        {
            return;
        }

        if (ended is not null)
        {
            WriteWhatWasEnded(context, moment, method, device, ended, agent);

            return;
        }

        logger.Log(
            LevelOf(moment),
            thrown,
            Line,
            moment,
            Plain(request.Method, LongestWord),
            RouteOf(context),
            AddressOf(context),
            SessionCookieOf(request),
            HandshakeCookieOf(request),
            method?.ToString() ?? Unsaid,
            Plain(device, AuthSession.LongestDeviceLabel),
            Plain(reason, LongestRoute),
            Plain(request.Headers[FetchSite].ToString(), LongestWord),
            agent);
    }

    private bool IsTheFirstToMoveIt(SessionHandle session, DateTime usedBefore)
    {
        lock (turn)
        {
            if (usesTold.TryGetValue(session, out DateTime told) && told == usedBefore)
            {
                return false;
            }

            if (usesTold.Count >= MostSessionsRemembered && !usesTold.ContainsKey(session))
            {
                usesTold.Clear();
            }

            usesTold[session] = usedBefore;

            return true;
        }
    }

    private static string AddressOf(HttpContext context)
        => context.Connection.RemoteIpAddress?.ToString() ?? Unsaid;

    private static string SessionCookieOf(HttpRequest request)
        => SessionCookie.CarriedBy(request) is null ? Absent : Carried;

    private static string HandshakeCookieOf(HttpRequest request)
        => request.Cookies.ContainsKey(OidcHandshake.MarkName) ? Carried : Absent;

    private static bool IsSaidOncePerQuiet(SignInMoment moment)
        => moment is SignInMoment.RefusedWithoutASessionCookie
            or SignInMoment.TheSessionCookieNamedNoSession
            or SignInMoment.TheSessionHadExpired
            or SignInMoment.TheSessionHadBeenRevoked;

    private static LogLevel LevelOf(SignInMoment moment)
        => moment is SignInMoment.TheWayToTheProviderCouldNotBeOpened
            or SignInMoment.TheWayBackFromTheProviderWasRefused
            or SignInMoment.ALocalSignInWasRefused
            or SignInMoment.ALocalSignInWasHeldOff
            ? LogLevel.Warning
            : LogLevel.Information;

    private static string RouteOf(HttpContext context) => Plain(RouteShape.Of(context), LongestRoute);

    private static string Plain(string? said, int longest) => PrintableText.Of(said, longest);

    private void WriteWhatWasEnded(
        HttpContext context,
        SignInMoment moment,
        AuthMethod? method,
        string? device,
        EndedSessions ended,
        string agent)
    {
        HttpRequest request = context.Request;

        logger.Log(
            LevelOf(moment),
            EndingLine,
            moment,
            Plain(request.Method, LongestWord),
            RouteOf(context),
            AddressOf(context),
            SessionCookieOf(request),
            HandshakeCookieOf(request),
            method?.ToString() ?? Unsaid,
            Plain(device, AuthSession.LongestDeviceLabel),
            ended.Count,
            ended.Method?.ToString() ?? Unsaid,
            Plain(ended.Device, AuthSession.LongestDeviceLabel),
            Plain(request.Headers[FetchSite].ToString(), LongestWord),
            agent);
    }

    private bool MaySay(SignInMoment moment, string agent)
    {
        DateTime now = clock.GetUtcNow().UtcDateTime;

        lock (turn)
        {
            if (lastSaid.TryGetValue((moment, agent), out DateTime said) && now - said < Quiet)
            {
                return false;
            }

            if (lastSaid.Count >= MostAgentsRemembered)
            {
                foreach ((SignInMoment Moment, string Agent) stale in lastSaid
                             .Where(entry => now - entry.Value >= Quiet)
                             .Select(entry => entry.Key)
                             .ToList())
                {
                    lastSaid.Remove(stale);
                }
            }

            if (lastSaid.Count >= MostAgentsRemembered && !lastSaid.ContainsKey((moment, agent)))
            {
                return false;
            }

            lastSaid[(moment, agent)] = now;

            return true;
        }
    }
}
