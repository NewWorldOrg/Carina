using System.Globalization;
using System.Text.Json;

using Carina.Api.Common;
using Carina.Api.Tests.Support;
using Carina.TestSupport;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.Logging;

namespace Carina.Api.Tests.Unit.App.Common;

[Trait("Category", "Unit")]
public sealed class UnhandledFailureMiddlewareTests
{
    private static readonly DateTimeOffset Noon = new(2031, 3, 4, 12, 0, 0, TimeSpan.Zero);

    private readonly RecordedStartup heard = new();

    private readonly WoundClock clock = new(Noon);

    [Fact]
    public async Task ARequestThatFailedIsAnsweredWithTheUsualEnvelope()
    {
        DefaultHttpContext context = Context();

        await Middleware(_ => throw new InvalidOperationException("no answer of its own"))
            .InvokeAsync(context);

        Assert.Equal(StatusCodes.Status500InternalServerError, context.Response.StatusCode);

        JsonElement answered = await ReadAsync(context);

        Assert.False(answered.GetProperty("status").GetBoolean());
        Assert.Equal(UnhandledFailureMiddleware.Message, answered.GetProperty("message").GetString());
        Assert.Equal(JsonValueKind.Null, answered.GetProperty("data").ValueKind);
        Assert.Contains(LogLevel.Error, Levels());
    }

    [Fact(DisplayName = "a failure after the answer began is one error naming the method and the route with the exception, and the connection is closed rather than the exception handed on")]
    public async Task AFailureAfterTheAnswerBeganIsWrittenDownAndTheConnectionIsClosed()
    {
        DefaultHttpContext context = Routed("GET", "/api/made-up/{id}/stream");
        ClosableConnection connection = new();
        context.Features.Set<IHttpRequestLifetimeFeature>(connection);
        var response = (StartableResponse)context.Features.Get<IHttpResponseFeature>()!;
        InvalidOperationException failure = new("half an answer is already out");

        await Middleware(_ =>
            {
                response.HasStarted = true;

                throw failure;
            })
            .InvokeAsync(context);

        SaidLine said = Assert.Single(Said());

        Assert.Equal(
            (LogLevel.Error, "GET /api/made-up/{id}/stream failed after its answer had begun; the connection was closed.", failure.ToString()),
            (said.Level, said.Text, said.Thrown));
        Assert.Equal(("GET", "/api/made-up/{id}/stream"), (said.Only("Method"), said.Only("Route")));
        Assert.True(connection.Closed);
        Assert.Equal(StatusCodes.Status200OK, context.Response.StatusCode);
    }

    [Theory(DisplayName = "an answer of 500 or above that the request gave for itself is one warning naming the method, the route and the status")]
    [InlineData(StatusCodes.Status500InternalServerError)]
    [InlineData(StatusCodes.Status502BadGateway)]
    [InlineData(StatusCodes.Status503ServiceUnavailable)]
    public async Task AnAnswerOfFiveHundredOrAboveIsOneWarning(int status)
    {
        DefaultHttpContext context = Routed("GET", "/api/made-up/{id}");

        await Middleware(Answering(status)).InvokeAsync(context);

        SaidLine said = Assert.Single(Said());

        Assert.Equal(
            (LogLevel.Warning, $"GET /api/made-up/{{id}} answered {status}. The same answer on this route is said once a minute.", string.Empty),
            (said.Level, said.Text, said.Thrown));
        Assert.Equal(
            ("GET", "/api/made-up/{id}", status.ToString(CultureInfo.InvariantCulture)),
            (said.Only("Method"), said.Only("Route"), said.Only("Status")));
        Assert.Equal(status, context.Response.StatusCode);
    }

    [Theory(DisplayName = "an answer below 500 is not written down")]
    [InlineData(StatusCodes.Status200OK)]
    [InlineData(StatusCodes.Status404NotFound)]
    [InlineData(StatusCodes.Status409Conflict)]
    [InlineData(499)]
    public async Task AnAnswerBelowFiveHundredIsNotWrittenDown(int status)
    {
        await Middleware(Answering(status)).InvokeAsync(Routed("GET", "/api/made-up/{id}"));

        Assert.Empty(Said());
    }

    [Fact(DisplayName = "the same failing answer on the same route is said once in the quiet span, and again after it")]
    public async Task TheSameFailingAnswerOnTheSameRouteIsSaidOnceInTheQuietSpan()
    {
        UnhandledFailureMiddleware middleware = Middleware(Answering(StatusCodes.Status503ServiceUnavailable));

        for (int asked = 0; asked < 5; asked++)
        {
            await middleware.InvokeAsync(Routed("GET", "/api/made-up/{id}"));
        }

        Assert.Single(Said());

        clock.Wind(UnhandledFailureMiddleware.Quiet);
        await middleware.InvokeAsync(Routed("GET", "/api/made-up/{id}"));

        Assert.Equal(2, Said().Count);
    }

    [Fact(DisplayName = "another route, another method or another status is not silenced by the first")]
    public async Task AnotherRouteMethodOrStatusIsNotSilencedByTheFirst()
    {
        UnhandledFailureMiddleware unreachable = Middleware(Answering(StatusCodes.Status503ServiceUnavailable));

        await unreachable.InvokeAsync(Routed("GET", "/api/made-up/{id}"));
        await unreachable.InvokeAsync(Routed("GET", "/api/made-up"));
        await unreachable.InvokeAsync(Routed("POST", "/api/made-up/{id}"));

        Assert.Equal(3, Said().Count);
    }

    [Fact(DisplayName = "a request that failed without an answer of its own is the error alone, not also a warning for the 500 written for it")]
    public async Task ARequestThatFailedWithoutAnAnswerIsTheErrorAlone()
    {
        await Middleware(_ => throw new InvalidOperationException("no answer of its own")).InvokeAsync(Context());

        Assert.Equal([LogLevel.Error], Levels());
    }

    [Fact]
    public async Task ARequestTheCallerAbandonedIsNotReportedAsAFailure()
    {
        var abandoned = new CancellationTokenSource();
        DefaultHttpContext context = Context();
        context.RequestAborted = abandoned.Token;

        await Assert.ThrowsAsync<TaskCanceledException>(
            () => Middleware(_ =>
                {
                    abandoned.Cancel();

                    return Task.FromCanceled(abandoned.Token);
                })
                .InvokeAsync(context));

        Assert.DoesNotContain(LogLevel.Error, Levels());
    }

    [Fact(DisplayName = "a failed request is written down by the shape of its route, so a ticket carried in its path never reaches the log")]
    public async Task AFailedRequestIsWrittenDownByTheShapeOfItsRoute()
    {
        const string ticket = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        DefaultHttpContext context = Context();
        context.Request.Method = "GET";
        context.Request.Path = $"/api/videos/0123/with-ticket/{ticket}/a-name.mp4";
        context.SetEndpoint(new RouteEndpoint(
            _ => Task.CompletedTask,
            RoutePatternFactory.Parse("/api/videos/{id}/with-ticket/{ticket}/{*name}"),
            0,
            EndpointMetadataCollection.Empty,
            "with the ticket in the path"));

        await Middleware(_ => throw new InvalidOperationException("no answer of its own")).InvokeAsync(context);

        string said = Assert.Single(Said()).Text;

        Assert.Contains("GET /api/videos/{id}/with-ticket/{ticket}/{*name}", said, StringComparison.Ordinal);
        Assert.DoesNotContain(ticket, said, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a failed request that matched no route is written down without its path")]
    public async Task AFailedRequestThatMatchedNoRouteIsWrittenDownWithoutItsPath()
    {
        DefaultHttpContext context = Context();
        context.Request.Path = "/somewhere/nobody/routed";

        await Middleware(_ => throw new InvalidOperationException("no answer of its own")).InvokeAsync(context);

        Assert.DoesNotContain("/somewhere/nobody/routed", Assert.Single(Said()).Text, StringComparison.Ordinal);
    }

    private static RequestDelegate Answering(int status)
        => context =>
        {
            context.Response.StatusCode = status;

            return Task.CompletedTask;
        };

    private static DefaultHttpContext Routed(string method, string route)
    {
        DefaultHttpContext context = Context();
        context.Request.Method = method;
        context.SetEndpoint(new RouteEndpoint(
            _ => Task.CompletedTask,
            RoutePatternFactory.Parse(route),
            0,
            EndpointMetadataCollection.Empty,
            route));

        return context;
    }

    private static DefaultHttpContext Context()
    {
        var context = new DefaultHttpContext();
        context.Features.Set<IHttpResponseFeature>(new StartableResponse());
        context.Request.Method = "POST";
        context.Request.Path = "/api/anything";
        context.Response.Body = new MemoryStream();

        return context;
    }

    private static async Task<JsonElement> ReadAsync(HttpContext context)
    {
        context.Response.Body.Position = 0;

        return (await JsonSerializer.DeserializeAsync<JsonElement>(context.Response.Body))!;
    }

    private IReadOnlyList<SaidLine> Said() => heard.By<UnhandledFailureMiddleware>();

    private IReadOnlyList<LogLevel> Levels() => [.. Said().Select(line => line.Level)];

    private UnhandledFailureMiddleware Middleware(RequestDelegate next)
        => new(next, heard.For<UnhandledFailureMiddleware>(), clock);

    private sealed class ClosableConnection : IHttpRequestLifetimeFeature
    {
        public bool Closed { get; private set; }

        public CancellationToken RequestAborted { get; set; }

        public void Abort() => Closed = true;
    }

    private sealed class StartableResponse : IHttpResponseFeature
    {
        public int StatusCode { get; set; } = StatusCodes.Status200OK;

        public string? ReasonPhrase { get; set; }

        public IHeaderDictionary Headers { get; set; } = new HeaderDictionary();

        public Stream Body { get; set; } = Stream.Null;

        public bool HasStarted { get; set; }

        public void OnStarting(Func<object, Task> callback, object state)
        {
        }

        public void OnCompleted(Func<object, Task> callback, object state)
        {
        }
    }
}
