using Carina.Api.Authentication;
using Carina.Api.Common;
using Carina.Api.Requests;
using Carina.Api.Responder;
using Carina.Api.Responder.Storage;
using Carina.Api.Services;

using Microsoft.AspNetCore.Mvc;

namespace Carina.Api.Controllers.Storage;

[ApiController]
[Route("api/storage/moves/plan")]
[EndpointEffect(EndpointEffect.Reading)]
public sealed class PlanRecordingMovesAction(RecordingMoveService moves) : ControllerBase
{
    [HttpPost]
    [Consumes("application/json")]
    [ProducesResponseType<BaseResponder<RecordingMovePlanResponder>>(StatusCodes.Status200OK)]
    [ProducesResponseType<BaseResponder<RecordingMovePlanResponder>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<BaseResponder<StorageRefusedResponder>>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<BaseResponder<StorageRefusedResponder>>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<BaseResponder<StorageRefusedResponder>>(StatusCodes.Status502BadGateway)]
    [ProducesResponseType<BaseResponder<StorageRefusedResponder>>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Invoke([FromBody] PlanRecordingMovesRequest? request, CancellationToken cancellationToken)
    {
        if (MoveAskingText.Read(request?.From, request?.Ids) is not { } wish)
        {
            return BadRequest(BaseResponder<RecordingMovePlanResponder>.Error(MoveAskingText.Description));
        }

        ServiceResult<RecordingMovesPlanned, StorageRefusal> planned = await moves.PlanAsync(wish, cancellationToken);

        return planned.IsSuccess
            ? Ok(BaseResponder<RecordingMovePlanResponder>.Success(RecordingMovePlanResponder.Of(planned.Data!)))
            : StatusCode(
                StorageStatus.Of(planned.ErrorType),
                new BaseResponder<StorageRefusedResponder>(
                    false,
                    planned.ErrorMessage!,
                    StorageRefusedResponder.Of(planned.ErrorType)));
    }
}
