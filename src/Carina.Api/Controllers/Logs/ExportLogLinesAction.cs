using Carina.Api.Authentication;
using Carina.Api.Common;
using Carina.Api.Responder;
using Carina.Api.Responder.Logs;
using Carina.Api.Services;
using Carina.Domain.Logs;

using Microsoft.AspNetCore.Mvc;

namespace Carina.Api.Controllers.Logs;

[ApiController]
[Route("api/logs/export")]
[EndpointEffect(EndpointEffect.Reading)]
public sealed class ExportLogLinesAction(LogLineService lines) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType<BaseResponder<LogLineListResponder>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<BaseResponder<LogExportSizeResponder>>(StatusCodes.Status413PayloadTooLarge)]
    public async Task<IActionResult> Invoke(
        [FromQuery] DateTimeOffset? from,
        [FromQuery] DateTimeOffset? to,
        [FromQuery] LogSource? source,
        [FromQuery] LogLevelChoice[]? level,
        [FromQuery] string? q,
        [FromQuery] string? recording,
        [FromQuery] bool? redact,
        CancellationToken cancellationToken)
    {
        if (LogLineFilters.Read(source, level, q, recording, from, to) is not { } filter)
        {
            return BadRequest(BaseResponder<LogLineListResponder>.Error(LogLineFilters.Refusal));
        }

        ServiceResult<LogExportStart> started = await lines.ExportAsync(filter, redact is true, cancellationToken);

        return started.IsSuccess
            ? new LogExportResult(started.Data!)
            : StatusCode(StatusCodes.Status413PayloadTooLarge, BaseResponder<LogExportSizeResponder>.Error(started.ErrorMessage!));
    }
}
