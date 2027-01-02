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
[Route("api/storage/disks")]
[EndpointEffect(EndpointEffect.Changing)]
public sealed class UseStorageDiskAction(StorageDiskService disks) : ControllerBase
{
    [HttpPost]
    [Consumes("application/json")]
    [ProducesResponseType<BaseResponder<StorageDiskResponder>>(StatusCodes.Status200OK)]
    [ProducesResponseType<BaseResponder<StorageDiskResponder>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<BaseResponder<StorageRefusedResponder>>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<BaseResponder<StorageRefusedResponder>>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<BaseResponder<StorageRefusedResponder>>(StatusCodes.Status502BadGateway)]
    [ProducesResponseType<BaseResponder<StorageRefusedResponder>>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Invoke([FromBody] UseStorageDiskRequest? request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request?.Folder))
        {
            return BadRequest(BaseResponder<StorageDiskResponder>.Error("folder: the folder of the disk to start using."));
        }

        ServiceResult<DiskLine, StorageRefusal> used = await disks.UseAsync(request.Folder, cancellationToken);

        return used.IsSuccess
            ? Ok(BaseResponder<StorageDiskResponder>.Success(StorageDiskResponder.Of(used.Data!)))
            : StatusCode(
                StorageStatus.Of(used.ErrorType),
                new BaseResponder<StorageRefusedResponder>(
                    false,
                    used.ErrorMessage!,
                    StorageRefusedResponder.Of(used.ErrorType)));
    }
}
