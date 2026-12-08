using Carina.Api.Responder;
using Carina.Infrastructure.Hosting;

namespace Carina.Api.Common;

public sealed class UnhandledFailureMiddleware(
    RequestDelegate next,
    ILogger<UnhandledFailureMiddleware> logger)
{
    public const string Message =
        "The request failed before it could answer for itself. The app log names the failure.";

    public const int MostRoutesRemembered = 256;

    public const string EndedWithoutAnAnswer =
        "{Method} {Route} ended without an answer of its own; a failure of the same kind on this route is not "
        + "written down again until the route answers below 500.";

    public const string EndedWithoutAnAnswerAgain =
        "{Method} {Route} ended without an answer of its own again, the same way as before.";

    private readonly FailingRoutes failing = new(MostRoutesRemembered);

    public async Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        try
        {
            await next(context);
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception failure) when (context.Response.HasStarted)
        {
            logger.LogError(
                failure,
                "{Method} {Route} failed after its answer had begun; the connection was closed.",
                context.Request.Method,
                RouteShape.Of(context));

            context.Abort();

            return;
        }
        catch (Exception failure)
        {
            string method = context.Request.Method;
            string route = RouteShape.Of(context);
            bool anew = failing.ThrowsAnew(method, route, FailureKind.Of(failure));

            try
            {
                context.Response.Clear();
                context.Response.StatusCode = StatusCodes.Status500InternalServerError;

                await context.Response.WriteAsJsonAsync(BaseResponder<object>.Error(Message));
            }
            finally
            {
                logger.Log(
                    anew ? LogLevel.Error : LogLevel.Debug,
                    failure,
                    anew ? EndedWithoutAnAnswer : EndedWithoutAnAnswerAgain,
                    method,
                    route);
            }

            return;
        }

        NoteWhetherTheAnswerSaysItFailed(context);
    }

    private void NoteWhetherTheAnswerSaysItFailed(HttpContext context)
    {
        int status = context.Response.StatusCode;
        string method = context.Request.Method;

        if (status < StatusCodes.Status500InternalServerError)
        {
            NoteThatItAnswersAgain(method, context);

            return;
        }

        string route = RouteShape.Of(context);

        if (!failing.FailsAnew(method, route, status))
        {
            return;
        }

        logger.LogWarning(
            "{Method} {Route} answered {Status}; it is not written down again until this route answers below 500.",
            method,
            route,
            status);
    }

    private void NoteThatItAnswersAgain(string method, HttpContext context)
    {
        if (!failing.Any)
        {
            return;
        }

        string route = RouteShape.Of(context);

        if (failing.AnswersAgain(method, route) is not { } failed)
        {
            return;
        }

        logger.LogInformation(
            "{Method} {Route} answers again after {Failed} answer(s) of 500 or above, {NotWrittenDown} of them not "
            + "written down.",
            method,
            route,
            failed.Answers,
            failed.NotWrittenDown);
    }
}
