using Carina.Api.Authentication;
using Carina.Api.Common;
using Carina.Api.Requests;
using Carina.Api.Responder;
using Carina.Api.Responder.Storage;
using Carina.Api.Services;

using Microsoft.AspNetCore.Mvc;

namespace Carina.Api.Controllers.Storage;

[ApiController]
[Route("api/storage/moves/forget")]
[EndpointEffect(EndpointEffect.Changing)]
public sealed class ForgetRecordingMovesAction(RecordingMoveService moves) : ControllerBase
{
    [HttpPost]
    [Consumes("application/json")]
    [ProducesResponseType<BaseResponder<RecordingMovesForgottenResponder>>(StatusCodes.Status200OK)]
    [ProducesResponseType<BaseResponder<RecordingMovesForgottenResponder>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<BaseResponder<StorageRefusedResponder>>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Invoke([FromBody] ForgetRecordingMovesRequest? request, CancellationToken cancellationToken)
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
            return BadRequest(BaseResponder<RecordingMovesForgottenResponder>.Error(MoveAskingText.Description));
        }

        ServiceResult<RecordingMovesForgotten, StorageRefusal> forgotten = await moves.ForgetAsync(wish, cancellationToken);

        return forgotten.IsSuccess
            ? Ok(BaseResponder<RecordingMovesForgottenResponder>.Success(RecordingMovesForgottenResponder.Of(forgotten.Data!)))
            : StatusCode(
                StorageStatus.Of(forgotten.ErrorType),
                new BaseResponder<StorageRefusedResponder>(
                    false,
                    forgotten.ErrorMessage!,
                    StorageRefusedResponder.Of(forgotten.ErrorType)));
    }
}
