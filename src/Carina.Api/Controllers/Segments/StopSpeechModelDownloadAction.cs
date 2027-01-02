using Carina.Api.Authentication;
using Carina.Api.Common;
using Carina.Api.Responder;
using Carina.Api.Responder.Segments;
using Carina.Api.Services;
using Carina.Domain.Segments;

using Microsoft.AspNetCore.Mvc;

namespace Carina.Api.Controllers.Segments;

[ApiController]
[Route("api/segments/speech-models/{id}/download")]
[EndpointEffect(EndpointEffect.Changing)]
public sealed class StopSpeechModelDownloadAction(SpeechModelService speechModels) : ControllerBase
{
    [HttpDelete]
    [ProducesResponseType<BaseResponder<SpeechModelResponder>>(StatusCodes.Status200OK)]
    [ProducesResponseType<BaseResponder<SpeechModelRefusedResponder>>(StatusCodes.Status404NotFound)]
    public IActionResult Invoke(string id)
    {
        ServiceResult<SpeechModelStanding, SpeechModelRefusal> stopped = speechModels.CallOff(id);

        return stopped.IsSuccess
            ? Ok(BaseResponder<SpeechModelResponder>.Success(SpeechModelResponder.Of(stopped.Data!)))
            : StatusCode(
                SpeechModelStatus.Of(stopped.ErrorType),
                new BaseResponder<SpeechModelRefusedResponder>(
                    false,
                    stopped.ErrorMessage!,
                    SpeechModelRefusedResponder.Of(stopped.ErrorType)));
    }
}
