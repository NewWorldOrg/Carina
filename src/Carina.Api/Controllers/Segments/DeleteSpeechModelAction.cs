using Carina.Api.Authentication;
using Carina.Api.Common;
using Carina.Api.Responder;
using Carina.Api.Responder.Segments;
using Carina.Api.Services;
using Carina.Domain.Segments;

using Microsoft.AspNetCore.Mvc;

namespace Carina.Api.Controllers.Segments;

[ApiController]
[Route("api/segments/speech-models/{id}")]
[EndpointEffect(EndpointEffect.Destructive)]
public sealed class DeleteSpeechModelAction(SpeechModelService speechModels) : ControllerBase
{
    [HttpDelete]
    [ProducesResponseType<BaseResponder<SpeechModelResponder>>(StatusCodes.Status200OK)]
    [ProducesResponseType<BaseResponder<SpeechModelRefusedResponder>>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<BaseResponder<SpeechModelRefusedResponder>>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Invoke(string id, CancellationToken cancellationToken)
    {
        ServiceResult<SpeechModelStanding, SpeechModelRefusal> deleted = await speechModels.DeleteAsync(id, cancellationToken);

        return deleted.IsSuccess
            ? Ok(BaseResponder<SpeechModelResponder>.Success(SpeechModelResponder.Of(deleted.Data!)))
            : StatusCode(
                SpeechModelStatus.Of(deleted.ErrorType),
                new BaseResponder<SpeechModelRefusedResponder>(
                    false,
                    deleted.ErrorMessage!,
                    SpeechModelRefusedResponder.Of(deleted.ErrorType)));
    }
}
