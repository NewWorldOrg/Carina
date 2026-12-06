using Carina.Api.Authentication;
using Carina.Api.Common;
using Carina.Api.Responder;
using Carina.Api.Responder.Logs;
using Carina.Api.Services;

using Microsoft.AspNetCore.Mvc;

namespace Carina.Api.Controllers.Logs;

[ApiController]
[Route("api/logs/settings")]
[EndpointEffect(EndpointEffect.Reading)]
public sealed class GetLogSettingsAction(LogSettingsService settings) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<BaseResponder<LogSettingsResponder>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Invoke(CancellationToken cancellationToken)
    {
        ServiceResult<LogSettingsRead> read = await settings.ReadAsync(cancellationToken);

        return Ok(BaseResponder<LogSettingsResponder>.Success(LogSettingsResponder.Of(read.Data!)));
    }
}
