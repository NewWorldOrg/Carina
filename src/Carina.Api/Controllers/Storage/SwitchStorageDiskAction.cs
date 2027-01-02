using Carina.Api.Authentication;
using Carina.Api.Common;
using Carina.Api.Requests;
using Carina.Api.Responder;
using Carina.Api.Responder.Storage;
using Carina.Api.Services;
using Carina.Domain.Recordings;

using Microsoft.AspNetCore.Mvc;

namespace Carina.Api.Controllers.Storage;

[ApiController]
[Route("api/storage/disks/{name}")]
[EndpointEffect(EndpointEffect.Changing)]
public sealed class SwitchStorageDiskAction(StorageDiskService disks) : ControllerBase
{
    [HttpPut]
    [Consumes("application/json")]
    [ProducesResponseType<BaseResponder<StorageDiskResponder>>(StatusCodes.Status200OK)]
    [ProducesResponseType<BaseResponder<StorageDiskResponder>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<BaseResponder<StorageRefusedResponder>>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<BaseResponder<StorageRefusedResponder>>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<BaseResponder<StorageRefusedResponder>>(StatusCodes.Status502BadGateway)]
    [ProducesResponseType<BaseResponder<StorageRefusedResponder>>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Invoke(
        string name,
        [FromBody] SwitchStorageDiskRequest? request,
        CancellationToken cancellationToken)
    {
        if (request?.InUse is not { } inUse)
        {
            return BadRequest(BaseResponder<StorageDiskResponder>.Error("inUse: true to record to the disk, false to stop."));
        }

        ServiceResult<DiskLine, StorageRefusal> switched = await disks.SwitchAsync(name, inUse, cancellationToken);

        return switched.IsSuccess
            ? Ok(BaseResponder<StorageDiskResponder>.Success(StorageDiskResponder.Of(switched.Data!)))
            : StatusCode(
                StorageStatus.Of(switched.ErrorType),
                new BaseResponder<StorageRefusedResponder>(
                    false,
                    switched.ErrorMessage!,
                    StorageRefusedResponder.Of(switched.ErrorType)));
    }
}
