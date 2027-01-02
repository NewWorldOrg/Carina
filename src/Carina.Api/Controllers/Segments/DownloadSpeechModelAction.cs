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
public sealed class DownloadSpeechModelAction(SpeechModelService speechModels) : ControllerBase
{
    [HttpPost]
    [ProducesResponseType<BaseResponder<SpeechModelResponder>>(StatusCodes.Status202Accepted)]
    [ProducesResponseType<BaseResponder<SpeechModelRefusedResponder>>(StatusCodes.Status404NotFound)]
    public IActionResult Invoke(string id)
    {
        ServiceResult<SpeechModelStanding, SpeechModelRefusal> asked = speechModels.Ask(id);

        return asked.IsSuccess
            ? Accepted(BaseResponder<SpeechModelResponder>.Success(SpeechModelResponder.Of(asked.Data!)))
            : StatusCode(
                SpeechModelStatus.Of(asked.ErrorType),
                new BaseResponder<SpeechModelRefusedResponder>(
                    false,
                    asked.ErrorMessage!,
                    SpeechModelRefusedResponder.Of(asked.ErrorType)));
    }
}
