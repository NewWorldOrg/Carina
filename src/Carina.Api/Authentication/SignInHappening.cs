using Carina.Domain.Auth;

namespace Carina.Api.Authentication;

public sealed record SignInHappening(
    SignInMoment Moment,
    AuthMethod? Method,
    string? Device,
    string? Reason,
    EndedSessions? Ended,
    Exception? Thrown = null)
{
    public static void Leave(
        HttpContext context,
        SignInMoment moment,
        AuthMethod? method = null,
        string? device = null,
        string? reason = null,
        EndedSessions? ended = null,
        Exception? thrown = null)
    {
        ArgumentNullException.ThrowIfNull(context);

        context.Features.Set(new SignInHappening(moment, method, device, reason, ended, thrown));
    }

    public static SignInHappening? LeftOn(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        return context.Features.Get<SignInHappening>();
    }
}
