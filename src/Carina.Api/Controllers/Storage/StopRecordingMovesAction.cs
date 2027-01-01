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
        if (string.IsNullOrWhiteSpace(request?.From))
        {
            return BadRequest(BaseResponder<RecordingMovesStoppedResponder>.Error(
                "from: the name of the disk whose moves stop."));
        }

        if (!OutputRoot.IsUsable(request.From))
        {
            return StatusCode(
                StatusCodes.Status404NotFound,
                new BaseResponder<StorageRefusedResponder>(
                    false,
                    "No disk has that name.",
                    StorageRefusedResponder.Of(StorageRefusal.NoSuchDisk)));
        }

        ServiceResult<RecordingMovesStopped, StorageRefusal> stopped =
            await moves.StopAsync(new OutputRoot(request.From), cancellationToken);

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
