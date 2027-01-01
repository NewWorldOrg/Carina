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
[Route("api/storage/moves")]
[EndpointEffect(EndpointEffect.Changing)]
public sealed class AskRecordingMovesAction(RecordingMoveService moves) : ControllerBase
{
    [HttpPost]
    [Consumes("application/json")]
    [ProducesResponseType<BaseResponder<RecordingMovesAskedResponder>>(StatusCodes.Status202Accepted)]
    [ProducesResponseType<BaseResponder<RecordingMovesAskedResponder>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<BaseResponder<StorageRefusedResponder>>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<BaseResponder<StorageRefusedResponder>>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<BaseResponder<StorageRefusedResponder>>(StatusCodes.Status502BadGateway)]
    [ProducesResponseType<BaseResponder<StorageRefusedResponder>>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Invoke([FromBody] AskRecordingMovesRequest? request, CancellationToken cancellationToken)
    {
        if (MoveAskingText.Read(request?.From, request?.Ids) is not { } wish)
        {
            return BadRequest(BaseResponder<RecordingMovesAskedResponder>.Error(MoveAskingText.Description));
        }

        if (string.IsNullOrWhiteSpace(request?.To))
        {
            return BadRequest(BaseResponder<RecordingMovesAskedResponder>.Error("to: the name of the disk to move to."));
        }

        if (!OutputRoot.IsUsable(request.To))
        {
            return StatusCode(
                StatusCodes.Status404NotFound,
                new BaseResponder<StorageRefusedResponder>(
                    false,
                    "No disk has that name.",
                    StorageRefusedResponder.Of(StorageRefusal.NoSuchDisk)));
        }

        ServiceResult<MoveAsked, StorageRefusal> asked =
            await moves.AskAsync(wish, new OutputRoot(request.To), cancellationToken);

        return asked.IsSuccess
            ? Accepted(BaseResponder<RecordingMovesAskedResponder>.Success(RecordingMovesAskedResponder.Of(asked.Data!)))
            : StatusCode(
                StorageStatus.Of(asked.ErrorType),
                new BaseResponder<StorageRefusedResponder>(
                    false,
                    asked.ErrorMessage!,
                    StorageRefusedResponder.Of(asked.ErrorType)));
    }
}
