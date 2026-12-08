using Carina.Api.Authentication;
using Carina.Api.Common;
using Carina.Api.Responder;
using Carina.Api.Responder.Logs;
using Carina.Api.Services;
using Carina.Domain.Logs;

using Microsoft.AspNetCore.Mvc;

namespace Carina.Api.Controllers.Logs;

[ApiController]
[Route("api/logs")]
[EndpointEffect(EndpointEffect.Reading)]
public sealed class ListLogLinesAction(LogLineService lines) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<BaseResponder<LogLineListResponder>>(StatusCodes.Status200OK)]
    [ProducesResponseType<BaseResponder<LogLineListResponder>>(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Invoke(
        [FromQuery] long? before,
        [FromQuery] long? after,
        [FromQuery] int? limit,
        [FromQuery] DateTimeOffset? from,
        [FromQuery] DateTimeOffset? to,
        [FromQuery] LogSource? source,
        [FromQuery] LogLevelChoice[]? level,
        [FromQuery] string? q,
        [FromQuery] string? recording,
        CancellationToken cancellationToken)
    {
        LogLineAsk? asked = LogLineFilters.Read(source, level, q, recording, from, to) is { } filter
            ? LogLineAsk.For(filter, before, after, limit)
            : null;

        if (asked is null)
        {
            return BadRequest(BaseResponder<LogLineListResponder>.Error(Refusal));
        }

        ServiceResult<LogLinePage> listed = await lines.ListAsync(asked, cancellationToken);

        return Ok(BaseResponder<LogLineListResponder>.Success(LogLineListResponder.Of(listed.Data!)));
    }

    private static string Refusal
        => "Lines older than one are asked for by its id as before, and lines newer than one by its id as after, "
            + "an id being at least 1 for before and at least 0 for after. A page holds at least one line; a size above "
            + $"{LogLineAsk.MostListed} is cut down to it, and {LogLineAsk.ListedByDefault} are listed when none is named. "
            + LogLineFilters.Refusal;
}
