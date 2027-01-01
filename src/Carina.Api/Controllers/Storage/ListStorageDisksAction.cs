using Carina.Api.Authentication;
using Carina.Api.Common;
using Carina.Api.Responder;
using Carina.Api.Responder.Storage;
using Carina.Api.Services;
using Carina.Infrastructure.Recordings;

using Microsoft.AspNetCore.Mvc;

namespace Carina.Api.Controllers.Storage;

[ApiController]
[Route("api/storage/disks")]
[EndpointEffect(EndpointEffect.Reading)]
public sealed class ListStorageDisksAction(StorageDiskService disks) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<BaseResponder<StorageDisksResponder>>(StatusCodes.Status200OK)]
    [ProducesResponseType<BaseResponder<StorageRefusedResponder>>(StatusCodes.Status502BadGateway)]
    [ProducesResponseType<BaseResponder<StorageRefusedResponder>>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Invoke(CancellationToken cancellationToken)
    {
        ServiceResult<DiskBoard, StorageRefusal> read = await disks.ListAsync(cancellationToken);

        return read.IsSuccess
            ? Ok(BaseResponder<StorageDisksResponder>.Success(StorageDisksResponder.Of(read.Data!)))
            : StatusCode(
                StorageStatus.Of(read.ErrorType),
                new BaseResponder<StorageRefusedResponder>(
                    false,
                    read.ErrorMessage!,
                    StorageRefusedResponder.Of(read.ErrorType)));
    }
}
