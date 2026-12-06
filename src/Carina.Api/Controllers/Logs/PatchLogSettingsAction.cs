using Carina.Api.Authentication;
using Carina.Api.Common;
using Carina.Api.Requests;
using Carina.Api.Responder;
using Carina.Api.Responder.Logs;
using Carina.Api.Services;

using Microsoft.AspNetCore.Mvc;

namespace Carina.Api.Controllers.Logs;

[ApiController]
[Route("api/logs/settings")]
[EndpointEffect(EndpointEffect.Changing)]
public sealed class PatchLogSettingsAction(LogSettingsService settings) : ControllerBase
{
    [HttpPatch]
    [Consumes("application/json")]
    [ProducesResponseType<BaseResponder<LogSettingsResponder>>(StatusCodes.Status200OK)]
    [ProducesResponseType<BaseResponder<LogSettingsResponder>>(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Invoke(
        [FromBody] PatchLogSettingsRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        ServiceResult<LogSettingsRead> changed = await settings.ChangeRetentionAsync(request.RetentionDays, cancellationToken);

        return changed.Data is { } read
            ? Ok(BaseResponder<LogSettingsResponder>.Success(LogSettingsResponder.Of(read)))
            : BadRequest(BaseResponder<LogSettingsResponder>.Error(changed.ErrorMessage!));
    }
}
