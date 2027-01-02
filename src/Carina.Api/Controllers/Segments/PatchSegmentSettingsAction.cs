using Carina.Api.Authentication;
using Carina.Api.Common;
using Carina.Api.Requests;
using Carina.Api.Responder;
using Carina.Api.Responder.Segments;
using Carina.Api.Services;
using Carina.Domain.Segments;

using Microsoft.AspNetCore.Mvc;

namespace Carina.Api.Controllers.Segments;

[ApiController]
[Route("api/segments/settings")]
[EndpointEffect(EndpointEffect.Changing)]
public sealed class PatchSegmentSettingsAction(SegmentSettingsService settings) : ControllerBase
{
    [HttpPatch]
    [Consumes("application/json")]
    [ProducesResponseType<BaseResponder<SegmentSettingsResponder>>(StatusCodes.Status200OK)]
    [ProducesResponseType<BaseResponder<SegmentSettingsResponder>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<BaseResponder<SpeechModelRefusedResponder>>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Invoke(
        [FromBody] PatchSegmentSettingsRequest? request,
        CancellationToken cancellationToken)
    {
        ServiceResult<SegmentSettingsInForce, SegmentSettingsRefusal> changed =
            await settings.ChangeAsync(request?.SkipThreshold, request?.SpeechModel, cancellationToken);

        if (changed.Data is { } settled)
        {
            return Ok(BaseResponder<SegmentSettingsResponder>.Success(SegmentSettingsResponder.Of(settled)));
        }

        return changed.ErrorType is SegmentSettingsRefusal.SpeechModelNotReady
            ? Conflict(new BaseResponder<SpeechModelRefusedResponder>(
                false,
                changed.ErrorMessage!,
                SpeechModelRefusedResponder.Of(SpeechModelRefusal.NotReady)))
            : BadRequest(BaseResponder<SegmentSettingsResponder>.Error(changed.ErrorMessage!));
    }
}
