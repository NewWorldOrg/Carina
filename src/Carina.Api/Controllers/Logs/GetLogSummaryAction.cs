using Carina.Api.Authentication;
using Carina.Api.Common;
using Carina.Api.Responder;
using Carina.Api.Responder.Logs;
using Carina.Api.Services;

using Microsoft.AspNetCore.Mvc;

namespace Carina.Api.Controllers.Logs;

[ApiController]
[Route("api/logs/summary")]
[EndpointEffect(EndpointEffect.Reading)]
public sealed class GetLogSummaryAction(LogLineService lines) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<BaseResponder<LogSummaryResponder>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Invoke(CancellationToken cancellationToken)
    {
        ServiceResult<LogSummaryRead> read = await lines.SummaryAsync(cancellationToken);

        return Ok(BaseResponder<LogSummaryResponder>.Success(LogSummaryResponder.Of(read.Data!)));
    }
}
