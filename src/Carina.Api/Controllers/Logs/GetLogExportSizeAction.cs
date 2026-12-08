using Carina.Api.Authentication;
using Carina.Api.Common;
using Carina.Api.Responder;
using Carina.Api.Responder.Logs;
using Carina.Api.Services;
using Carina.Domain.Logs;

using Microsoft.AspNetCore.Mvc;

namespace Carina.Api.Controllers.Logs;

[ApiController]
[Route("api/logs/export/size")]
[EndpointEffect(EndpointEffect.Reading)]
public sealed class GetLogExportSizeAction(LogLineService lines) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<BaseResponder<LogExportSizeResponder>>(StatusCodes.Status200OK)]
    [ProducesResponseType<BaseResponder<LogExportSizeResponder>>(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Invoke(
        [FromQuery] DateTimeOffset? from,
        [FromQuery] DateTimeOffset? to,
        [FromQuery] LogSource? source,
        [FromQuery] LogLevelChoice[]? level,
        [FromQuery] string? q,
        [FromQuery] string? recording,
        CancellationToken cancellationToken)
    {
        if (LogLineFilters.Read(source, level, q, recording, from, to) is not { } filter)
        {
            return BadRequest(BaseResponder<LogExportSizeResponder>.Error(LogLineFilters.Refusal));
        }

        ServiceResult<LogExportSize> measured = await lines.SizeAsync(filter, cancellationToken);

        return Ok(BaseResponder<LogExportSizeResponder>.Success(LogExportSizeResponder.Of(measured.Data!)));
    }
}
