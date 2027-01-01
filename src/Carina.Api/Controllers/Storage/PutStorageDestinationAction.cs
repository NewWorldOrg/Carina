using Carina.Api.Authentication;
using Carina.Api.Common;
using Carina.Api.Requests;
using Carina.Api.Responder;
using Carina.Api.Responder.Storage;
using Carina.Api.Services;

using Microsoft.AspNetCore.Mvc;

namespace Carina.Api.Controllers.Storage;

[ApiController]
[Route("api/storage/destination")]
[EndpointEffect(EndpointEffect.Changing)]
public sealed class PutStorageDestinationAction(StorageDiskService disks) : ControllerBase
{
    [HttpPut]
    [Consumes("application/json")]
    [ProducesResponseType<BaseResponder<StorageDestinationResponder>>(StatusCodes.Status200OK)]
    [ProducesResponseType<BaseResponder<StorageDestinationResponder>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<BaseResponder<StorageRefusedResponder>>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<BaseResponder<StorageRefusedResponder>>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Invoke(
        [FromBody] PutStorageDestinationRequest? request,
        CancellationToken cancellationToken)
    {
        if (request is null)
        {
            return BadRequest(BaseResponder<StorageDestinationResponder>.Error(
                "fixed: the name of the disk new recordings go to, or null to choose by the room each disk has."));
        }

        ServiceResult<StorageDestination, StorageRefusal> settled = await disks.FixAsync(request.Fixed, cancellationToken);

        return settled.IsSuccess
            ? Ok(BaseResponder<StorageDestinationResponder>.Success(StorageDestinationResponder.Of(settled.Data!)))
            : StatusCode(
                StorageStatus.Of(settled.ErrorType),
                new BaseResponder<StorageRefusedResponder>(
                    false,
                    settled.ErrorMessage!,
                    StorageRefusedResponder.Of(settled.ErrorType)));
    }
}
