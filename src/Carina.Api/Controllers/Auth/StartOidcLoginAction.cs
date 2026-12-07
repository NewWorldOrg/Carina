using Carina.Api.Authentication;
using Carina.Api.Common;
using Carina.Api.Services;
using Carina.Domain.Auth;

using Microsoft.AspNetCore.Mvc;

namespace Carina.Api.Controllers.Auth;

[ApiController]
[Route(OidcHandshake.StartRoute)]
[EndpointEffect(EndpointEffect.Reading)]
[ApiExplorerSettings(IgnoreApi = true)]
public sealed class StartOidcLoginAction(OidcLoginService logins) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Invoke(
        [FromQuery(Name = LoginRedirect.ReturnKey)] string? next,
        CancellationToken cancellationToken)
    {
        NeverStored.Mark(Response);

        ServiceResult<OidcStart> asked = await logins.StartAsync(
            new OidcStartAttempt(
                OidcHandshake.MarkCarriedBy(Request),
                next,
                OidcHandshake.ArrivedAt(Request)),
            cancellationToken);

        OidcStart start = asked.Data!;

        if (start.Authorize is not { } authorize || start.BrowserMark is not { } mark)
        {
            SignInHappening.Leave(
                HttpContext,
                SignInMoment.TheWayToTheProviderCouldNotBeOpened,
                reason: start.Reason,
                thrown: start.Fault?.Thrown);

            return Redirect(LoginRedirect.AfterAFailedSignIn(next));
        }

        SignInHappening.Leave(HttpContext, SignInMoment.TheWayToTheProviderWasOpened);

        Response.Cookies.Append(
            OidcHandshake.MarkName,
            mark,
            OidcHandshake.MarkCookie(Request.IsHttps, start.MarkLifetime));

        return Redirect(authorize.AbsoluteUri);
    }
}
