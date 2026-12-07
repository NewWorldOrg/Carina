using Carina.Api.Common;
using Carina.Api.Responder;

using Microsoft.Net.Http.Headers;

namespace Carina.Api.Authentication;

public sealed class StateChangingRequestMiddleware(
    RequestDelegate next,
    ILogger<StateChangingRequestMiddleware> logger,
    TimeProvider clock)
{
    public const string RequiredContentType = "application/json";

    public const int LongestOrigin = 120;

    public const int LongestAgent = 200;

    public const int MostAgentsRemembered = 256;

    public static readonly TimeSpan Quiet = TimeSpan.FromMinutes(1);

    private readonly OncePerQuiet refusals = new(clock, Quiet, MostAgentsRemembered);

    public Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (!ChangesState(context) || context.GetEndpoint().IsOpenToTheFrame())
        {
            return next(context);
        }

        if (!RequestOrigin.NamesThisOne(context.Request))
        {
            NoteAnOriginThatIsNotThisOne(context);

            return RefuseAsync(
                context,
                StatusCodes.Status403Forbidden,
                "A request that changes state is answered only when it names this origin.");
        }

        if (AsksForJson(context.Request) && !CarriesJson(context.Request))
        {
            return RefuseAsync(
                context,
                StatusCodes.Status415UnsupportedMediaType,
                $"A request that changes state and carries a body carries {RequiredContentType}.");
        }

        return next(context);
    }

    private void NoteAnOriginThatIsNotThisOne(HttpContext context)
    {
        HttpRequest request = context.Request;

        if (!refusals.MaySay(PrintableText.Of(request.Headers.UserAgent.ToString(), LongestAgent)))
        {
            return;
        }

        logger.LogWarning(
            "{Method} {Route} was refused because its Origin {Origin} is not this one, which is read as {Here}. "
            + "The same refusal from the same agent is said once a minute.",
            request.Method,
            RouteShape.Of(context),
            PrintableText.Of(request.Headers.Origin.ToString(), LongestOrigin),
            PrintableText.Of(RequestOrigin.Here(request), LongestOrigin));
    }

    private static bool ChangesState(HttpContext context)
        => context.GetEndpoint().DeclaredEffect() is not null && !IsSafe(context.Request.Method);

    private static bool IsSafe(string method)
        => HttpMethods.IsGet(method)
           || HttpMethods.IsHead(method)
           || HttpMethods.IsOptions(method)
           || HttpMethods.IsTrace(method);

    private static bool AsksForJson(HttpRequest request)
        => !HttpMethods.IsDelete(request.Method) || CarriesABody(request);

    private static bool CarriesABody(HttpRequest request)
        => request.ContentLength > 0 || request.Headers.ContainsKey(HeaderNames.ContentType);

    private static bool CarriesJson(HttpRequest request)
        => MediaTypeHeaderValue.TryParse(request.ContentType, out MediaTypeHeaderValue? media)
           && media.MediaType.Equals(RequiredContentType, StringComparison.OrdinalIgnoreCase);

    private static Task RefuseAsync(HttpContext context, int status, string message)
    {
        context.Response.StatusCode = status;

        return context.Response.WriteAsJsonAsync(BaseResponder<string>.Error(message));
    }
}
