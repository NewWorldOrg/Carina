using Carina.Api.Authentication;
using Carina.Api.Common;
using Carina.Api.Requests;
using Carina.Api.Responder;
using Carina.Api.Responder.Storage;
using Carina.Api.Services;

using Microsoft.AspNetCore.Mvc;

namespace Carina.Api.Controllers.Storage;

[ApiController]
[Route("api/storage/moves/stop")]
[EndpointEffect(EndpointEffect.Changing)]
public sealed class StopRecordingMovesAction(RecordingMoveService moves) : ControllerBase
{
    [HttpPost]
    [Consumes("application/json")]
    [ProducesResponseType<BaseResponder<RecordingMovesStoppedResponder>>(StatusCodes.Status200OK)]
    [ProducesResponseType<BaseResponder<RecordingMovesStoppedResponder>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<BaseResponder<StorageRefusedResponder>>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Invoke([FromBody] StopRecordingMovesRequest? request, CancellationToken cancellationToken)
    {
        if (MoveAskingText.NamesADiskNoneCanBe(request?.From, request?.Ids))
        {
            return StatusCode(
                StatusCodes.Status404NotFound,
                new BaseResponder<StorageRefusedResponder>(
                    false,
                    "No disk has that name.",
                    StorageRefusedResponder.Of(StorageRefusal.NoSuchDisk)));
        }

        if (MoveAskingText.Read(request?.From, request?.Ids) is not { } wish)
        {
            return BadRequest(BaseResponder<RecordingMovesStoppedResponder>.Error(MoveAskingText.Description));
        }

        ServiceResult<RecordingMovesStopped, StorageRefusal> stopped = await moves.StopAsync(wish, cancellationToken);

        return stopped.IsSuccess
            ? Ok(BaseResponder<RecordingMovesStoppedResponder>.Success(RecordingMovesStoppedResponder.Of(stopped.Data!)))
            : StatusCode(
                StorageStatus.Of(stopped.ErrorType),
                new BaseResponder<StorageRefusedResponder>(
                    false,
                    stopped.ErrorMessage!,
                    StorageRefusedResponder.Of(stopped.ErrorType)));
    }
}
