using Carina.Api.Services;

using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;

namespace Carina.Api.Responder.Logs;

public sealed class LogExportResult(LogExportStart start) : IActionResult
{
    public async Task ExecuteResultAsync(ActionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        HttpResponse response = context.HttpContext.Response;
        ContentDispositionHeaderValue disposition = new("attachment");
        disposition.SetHttpFileName(start.FileName);

        response.StatusCode = StatusCodes.Status200OK;
        response.ContentType = start.MediaType;
        response.Headers.ContentDisposition = disposition.ToString();

        await start.WriteAsync(response.Body, context.HttpContext.RequestAborted);
    }
}
