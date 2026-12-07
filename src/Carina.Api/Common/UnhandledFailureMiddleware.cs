using Carina.Api.Responder;

namespace Carina.Api.Common;

public sealed class UnhandledFailureMiddleware(
    RequestDelegate next,
    ILogger<UnhandledFailureMiddleware> logger,
    TimeProvider clock)
{
    public const string Message =
        "The request failed before it could answer for itself. The app log names the failure.";

    public const int MostAnswersRemembered = 256;

    public static readonly TimeSpan Quiet = TimeSpan.FromMinutes(1);

    private readonly OncePerQuiet answersThatFailed = new(clock, Quiet, MostAnswersRemembered);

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
            logger.LogError(
                failure,
                "{Method} {Route} ended without an answer of its own.",
                context.Request.Method,
                RouteShape.Of(context));

            context.Response.Clear();
            context.Response.StatusCode = StatusCodes.Status500InternalServerError;

            await context.Response.WriteAsJsonAsync(BaseResponder<object>.Error(Message));

            return;
        }

        NoteAnAnswerThatSaysItFailed(context);
    }

    private void NoteAnAnswerThatSaysItFailed(HttpContext context)
    {
        int status = context.Response.StatusCode;

        if (status < StatusCodes.Status500InternalServerError)
        {
            return;
        }

        string method = context.Request.Method;
        string route = RouteShape.Of(context);

        if (!answersThatFailed.MaySay($"{method} {route} {status}"))
        {
            return;
        }

        logger.LogWarning(
            "{Method} {Route} answered {Status}. The same answer on this route is said once a minute.",
            method,
            route,
            status);
    }
}
