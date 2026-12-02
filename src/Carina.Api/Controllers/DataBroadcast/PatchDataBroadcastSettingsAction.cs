using Carina.Api.Authentication;
using Carina.Api.Common;
using Carina.Api.Requests;
using Carina.Api.Responder;
using Carina.Api.Responder.DataBroadcast;
using Carina.Api.Services;
using Carina.Domain.DataBroadcast;

using Microsoft.AspNetCore.Mvc;

namespace Carina.Api.Controllers.DataBroadcast;

[ApiController]
[Route("api/data-broadcast/settings")]
[EndpointEffect(EndpointEffect.Changing)]
public sealed class PatchDataBroadcastSettingsAction(DataBroadcastSettingsService settings) : ControllerBase
{
    [HttpPatch]
    [Consumes("application/json")]
    [ProducesResponseType<BaseResponder<DataBroadcastSettingsResponder>>(StatusCodes.Status200OK)]
    [ProducesResponseType<BaseResponder<DataBroadcastSettingsResponder>>(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Invoke(
        [FromBody] PatchDataBroadcastSettingsRequest? request,
        CancellationToken cancellationToken)
    {
        DataBroadcastSwitchesAsked asked = new(
            request?.OpensAutomatically,
            request?.AllowsCommunication,
            request?.HandsTheReceiverId,
            request?.AllowsHybridcast,
            request?.PlaysSounds);

        ServiceResult<DataBroadcastSettingsStanding> switched = await settings.SwitchAsync(asked, cancellationToken);

        return switched.Data is { } standing
            ? Ok(BaseResponder<DataBroadcastSettingsResponder>.Success(DataBroadcastSettingsResponder.Of(standing)))
            : BadRequest(BaseResponder<DataBroadcastSettingsResponder>.Error(switched.ErrorMessage!));
    }
}
