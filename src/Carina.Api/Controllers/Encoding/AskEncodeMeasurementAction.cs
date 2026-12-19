using Carina.Api.Authentication;
using Carina.Api.Common;
using Carina.Api.Responder;
using Carina.Api.Responder.Encoding;
using Carina.Api.Services;

using Microsoft.AspNetCore.Mvc;

namespace Carina.Api.Controllers.Encoding;

[ApiController]
[Route("api/encoding/measurement")]
[EndpointEffect(EndpointEffect.Changing)]
public sealed class AskEncodeMeasurementAction(EncodeAutoRunService autoRun) : ControllerBase
{
    [HttpPost]
    [ProducesResponseType<BaseResponder<EncodeAutoRunResponder>>(StatusCodes.Status202Accepted)]
    [ProducesResponseType<BaseResponder<EncodeAutoRunResponder>>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Invoke(CancellationToken cancellationToken)
    {
        ServiceResult<EncodeAutoRunReading> asked = await autoRun.MeasureAgainAsync(cancellationToken);

        return asked.Data is { } standing
            ? Accepted(BaseResponder<EncodeAutoRunResponder>.Success(EncodeAutoRunResponder.Of(standing, autoRun.Cores)))
            : Conflict(BaseResponder<EncodeAutoRunResponder>.Error(asked.ErrorMessage!));
    }
}
