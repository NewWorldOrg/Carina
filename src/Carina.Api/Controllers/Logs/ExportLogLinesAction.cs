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
    public async Task<IActionResult> Invoke(
        [FromQuery] LogSource? source,
        [FromQuery] LogLevelChoice[]? level,
        [FromQuery] string? q,
        [FromQuery] string? recording,
        CancellationToken cancellationToken)
    {
        if (LogLineFilters.Read(source, level, q, recording) is not { } filter)
        {
            return BadRequest(BaseResponder<LogLineListResponder>.Error(LogLineFilters.Refusal));
        }

        ServiceResult<LogExportFile> exported = await lines.ExportAsync(filter, cancellationToken);
        LogExportFile file = exported.Data!;

        return File(file.Content, LogExportText.MediaType, file.FileName);
    }
}
