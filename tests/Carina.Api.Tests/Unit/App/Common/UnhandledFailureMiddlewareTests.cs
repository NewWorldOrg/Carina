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
    private readonly RecordedStartup heard = new();

    private readonly HandTurnedClock clock = new();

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
            (LogLevel.Warning, $"GET /api/made-up/{{id}} answered {status}; it is not written down again until this route answers below 500.", string.Empty),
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

    [Fact(DisplayName = "the same failing answer on the same route is said once for as long as it lasts")]
    public async Task TheSameFailingAnswerOnTheSameRouteIsSaidOnceForAsLongAsItLasts()
    {
        UnhandledFailureMiddleware middleware = Middleware(Answering(StatusCodes.Status503ServiceUnavailable));

        for (int asked = 0; asked < 500; asked++)
        {
            await middleware.InvokeAsync(Routed("GET", "/api/made-up/{id}"));
        }

        Assert.Equal([LogLevel.Warning], Levels());
    }

    [Fact(DisplayName = "when a failing route next answers below 500, one information says it answers again and how many answers failed, and a later failure is a warning again")]
    public async Task WhenAFailingRouteAnswersAgainOneInformationSaysSoWithTheCount()
    {
        int status = StatusCodes.Status503ServiceUnavailable;
        UnhandledFailureMiddleware middleware = Middleware(context =>
        {
            context.Response.StatusCode = status;

            return Task.CompletedTask;
        });

        for (int asked = 0; asked < 3; asked++)
        {
            await middleware.InvokeAsync(Routed("GET", "/api/made-up/{id}"));
        }

        status = StatusCodes.Status404NotFound;
        await middleware.InvokeAsync(Routed("GET", "/api/made-up/{id}"));
        await middleware.InvokeAsync(Routed("GET", "/api/made-up/{id}"));

        Assert.Equal([LogLevel.Warning, LogLevel.Information], Levels());

        SaidLine again = Said()[1];

        Assert.Equal(
            ("GET /api/made-up/{id} answers again after 3 answer(s) of 500 or above, 2 of them not written down.", string.Empty),
            (again.Text, again.Thrown));
        Assert.Equal(
            ("GET", "/api/made-up/{id}", "3", "2"),
            (again.Only("Method"), again.Only("Route"), again.Only("Failed"), again.Only("NotWrittenDown")));

        status = StatusCodes.Status503ServiceUnavailable;
        await middleware.InvokeAsync(Routed("GET", "/api/made-up/{id}"));

        Assert.Equal([LogLevel.Warning, LogLevel.Information, LogLevel.Warning], Levels());
    }

    [Fact(DisplayName = "another status on a route that is already failing is one more warning, and the count when it answers again covers both")]
    public async Task AnotherStatusOnAFailingRouteIsOneMoreWarning()
    {
        int status = StatusCodes.Status503ServiceUnavailable;
        UnhandledFailureMiddleware middleware = Middleware(context =>
        {
            context.Response.StatusCode = status;

            return Task.CompletedTask;
        });

        await middleware.InvokeAsync(Routed("GET", "/api/made-up/{id}"));
        status = StatusCodes.Status502BadGateway;
        await middleware.InvokeAsync(Routed("GET", "/api/made-up/{id}"));
        await middleware.InvokeAsync(Routed("GET", "/api/made-up/{id}"));
        status = StatusCodes.Status503ServiceUnavailable;
        await middleware.InvokeAsync(Routed("GET", "/api/made-up/{id}"));
        status = StatusCodes.Status200OK;
        await middleware.InvokeAsync(Routed("GET", "/api/made-up/{id}"));

        Assert.Equal(
            [(LogLevel.Warning, "503"), (LogLevel.Warning, "502"), (LogLevel.Information, "4")],
            Said().Select(line => (line.Level, line.Values.Single(held => held.Key is "Status" or "Failed").Value?.ToString())));
    }

    [Fact(DisplayName = "another route or another method is not silenced by the first, and its answering does not speak for the first")]
    public async Task AnotherRouteOrMethodIsNotSilencedByTheFirst()
    {
        UnhandledFailureMiddleware unreachable = Middleware(Answering(StatusCodes.Status503ServiceUnavailable));
        UnhandledFailureMiddleware answering = Middleware(Answering(StatusCodes.Status200OK));

        await unreachable.InvokeAsync(Routed("GET", "/api/made-up/{id}"));
        await unreachable.InvokeAsync(Routed("GET", "/api/made-up"));
        await unreachable.InvokeAsync(Routed("POST", "/api/made-up/{id}"));

        Assert.Equal([LogLevel.Warning, LogLevel.Warning, LogLevel.Warning], Levels());

        await unreachable.InvokeAsync(Routed("GET", "/api/made-up/{id}"));
        await answering.InvokeAsync(Routed("GET", "/api/made-up/{id}"));

        Assert.Equal(3, Said().Count);
    }

    [Fact(DisplayName = "no more failing routes are remembered than the bound, a route past it is not written down, and it is once a remembered one answers again")]
    public async Task NoMoreFailingRoutesAreRememberedThanTheBound()
    {
        int status = StatusCodes.Status503ServiceUnavailable;
        UnhandledFailureMiddleware middleware = Middleware(context =>
        {
            context.Response.StatusCode = status;

            return Task.CompletedTask;
        });

        for (int route = 0; route < UnhandledFailureMiddleware.MostRoutesRemembered; route++)
        {
            await middleware.InvokeAsync(Routed("GET", $"/api/made-up/{route}"));
        }

        await middleware.InvokeAsync(Routed("GET", "/api/made-up/one-too-many"));

        Assert.Equal(UnhandledFailureMiddleware.MostRoutesRemembered, Said().Count);

        status = StatusCodes.Status200OK;
        await middleware.InvokeAsync(Routed("GET", "/api/made-up/one-too-many"));
        await middleware.InvokeAsync(Routed("GET", "/api/made-up/0"));
        status = StatusCodes.Status503ServiceUnavailable;
        await middleware.InvokeAsync(Routed("GET", "/api/made-up/one-too-many"));

        Assert.Equal(
            [
                (LogLevel.Information, "GET /api/made-up/0 answers again after 1 answer(s) of 500 or above, 0 of them not written down."),
                (LogLevel.Warning, "GET /api/made-up/one-too-many answered 503; it is not written down again until this route answers below 500."),
            ],
            Said().Skip(UnhandledFailureMiddleware.MostRoutesRemembered).Select(line => (line.Level, line.Text)));
    }

    [Fact(DisplayName = "a request that failed without an answer of its own is the error alone, not also a warning for the 500 written for it")]
    public async Task ARequestThatFailedWithoutAnAnswerIsTheErrorAlone()
    {
        InvalidOperationException failure = new("no answer of its own");

        await Middleware(_ => throw failure).InvokeAsync(Routed("GET", "/api/made-up/{id}"));

        SaidLine said = Assert.Single(Said());

        Assert.Equal(
            (LogLevel.Error, "GET /api/made-up/{id} ended without an answer of its own; a failure of the same kind on this route is not written down again until the route answers below 500.", failure.ToString()),
            (said.Level, said.Text, said.Thrown));
        Assert.Equal(("GET", "/api/made-up/{id}"), (said.Only("Method"), said.Only("Route")));
    }

    [Fact(DisplayName = "requests that go on failing the same way on one route are one error and then debug with the exception, so a store that is away while a screen asks is one error for each route")]
    public async Task RequestsThatGoOnFailingTheSameWayOnOneRouteAreOneError()
    {
        UnhandledFailureMiddleware middleware = Middleware(_ => throw new InvalidOperationException("the store is away"));

        for (int asked = 0; asked < 200; asked++)
        {
            DefaultHttpContext context = Routed("GET", "/api/made-up/{id}");

            await middleware.InvokeAsync(context);

            Assert.Equal(StatusCodes.Status500InternalServerError, context.Response.StatusCode);
        }

        Assert.Equal(
            [LogLevel.Error, .. Enumerable.Repeat(LogLevel.Debug, 199)],
            Levels());

        SaidLine again = Said()[^1];

        Assert.Equal(
            "GET /api/made-up/{id} ended without an answer of its own again, the same way as before.",
            again.Text);
        Assert.Contains("the store is away", again.Thrown, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a failure of another kind on a route that is already failing is an error of its own, and so is the same kind on another route")]
    public async Task AFailureOfAnotherKindOrOnAnotherRouteIsAnErrorOfItsOwn()
    {
        Exception thrown = new InvalidOperationException("made up");
        UnhandledFailureMiddleware middleware = Middleware(_ => throw thrown);

        await middleware.InvokeAsync(Routed("GET", "/api/made-up/{id}"));
        thrown = new InvalidOperationException("made up", new IOException("made up"));
        await middleware.InvokeAsync(Routed("GET", "/api/made-up/{id}"));
        await middleware.InvokeAsync(Routed("GET", "/api/made-up/{id}"));
        await middleware.InvokeAsync(Routed("GET", "/api/made-up"));
        await middleware.InvokeAsync(Routed("POST", "/api/made-up/{id}"));

        Assert.Equal(
            [LogLevel.Error, LogLevel.Error, LogLevel.Debug, LogLevel.Error, LogLevel.Error],
            Levels());
    }

    [Fact(DisplayName = "when a route that threw next answers below 500, one information says it answers again, how many answers failed and how many of them were not written down, and a later failure is an error again")]
    public async Task WhenARouteThatThrewAnswersAgainOneInformationSaysHowManyWereNotWrittenDown()
    {
        bool fails = true;
        UnhandledFailureMiddleware middleware = Middleware(_ => fails
            ? throw new InvalidOperationException("no answer of its own")
            : Task.CompletedTask);

        for (int asked = 0; asked < 6; asked++)
        {
            await middleware.InvokeAsync(Routed("GET", "/api/made-up/{id}"));
        }

        fails = false;
        await middleware.InvokeAsync(Routed("GET", "/api/made-up/{id}"));
        await middleware.InvokeAsync(Routed("GET", "/api/made-up/{id}"));

        SaidLine again = Assert.Single(Said(), line => line.Level is LogLevel.Information);

        Assert.Equal(
            ("GET /api/made-up/{id} answers again after 6 answer(s) of 500 or above, 5 of them not written down.", string.Empty),
            (again.Text, again.Thrown));
        Assert.Equal(LogLevel.Information, Levels()[^1]);

        fails = true;
        await middleware.InvokeAsync(Routed("GET", "/api/made-up/{id}"));

        Assert.Equal(LogLevel.Error, Levels()[^1]);
    }

    [Fact(DisplayName = "a failure without an answer that goes on on a route is an error again once a day, with how many and for how long, so that it is still in the log after the first error is gone")]
    public async Task AFailureThatGoesOnOnARouteIsAnErrorAgainOnceADay()
    {
        UnhandledFailureMiddleware middleware = Middleware(_ => throw new InvalidOperationException("made up"));

        await middleware.InvokeAsync(Routed("GET", "/api/made-up/{id}"));
        clock.Turn(TimeSpan.FromHours(12));
        await middleware.InvokeAsync(Routed("GET", "/api/made-up/{id}"));
        clock.Turn(TimeSpan.FromHours(12));
        await middleware.InvokeAsync(Routed("GET", "/api/made-up/{id}"));
        clock.Turn(TimeSpan.FromHours(1));
        await middleware.InvokeAsync(Routed("GET", "/api/made-up/{id}"));

        Assert.Equal([LogLevel.Error, LogLevel.Debug, LogLevel.Error, LogLevel.Debug], Levels());
        SaidLine again = Said()[2];
        Assert.Equal(
            "GET /api/made-up/{id} has ended without an answer of its own the same way for 86400 second(s), 3 "
            + "time(s) now; it is written down again in a day if it goes on.",
            again.Text);
        Assert.NotEqual(string.Empty, again.Thrown);
    }

    [Fact(DisplayName = "an answer of 500 or above that goes on on a route is a warning again once a day, with how many and for how long")]
    public async Task AnAnswerOfFiveHundredThatGoesOnIsAWarningAgainOnceADay()
    {
        UnhandledFailureMiddleware middleware = Middleware(Answering(StatusCodes.Status503ServiceUnavailable));

        await middleware.InvokeAsync(Routed("GET", "/api/made-up/{id}"));
        clock.Turn(TimeSpan.FromHours(23));
        await middleware.InvokeAsync(Routed("GET", "/api/made-up/{id}"));
        clock.Turn(TimeSpan.FromHours(1));
        await middleware.InvokeAsync(Routed("GET", "/api/made-up/{id}"));

        Assert.Equal([LogLevel.Warning, LogLevel.Warning], Levels());
        Assert.Equal(
            "GET /api/made-up/{id} has answered 503 for 86400 second(s), 3 answer(s) of 500 or above now; it is "
            + "written down again in a day if it goes on.",
            Said()[1].Text);
    }

    [Fact(DisplayName = "an answer of 500 or above the request gave for itself and a failure without an answer on the same route are counted together when the route answers again")]
    public async Task AnAnswerOfFiveHundredAndAFailureOnTheSameRouteAreCountedTogether()
    {
        Func<HttpContext, Task> next = _ => throw new InvalidOperationException("made up");
        UnhandledFailureMiddleware middleware = Middleware(context => next(context));

        await middleware.InvokeAsync(Routed("GET", "/api/made-up/{id}"));
        next = Answering(StatusCodes.Status503ServiceUnavailable).Invoke;
        await middleware.InvokeAsync(Routed("GET", "/api/made-up/{id}"));
        await middleware.InvokeAsync(Routed("GET", "/api/made-up/{id}"));
        next = Answering(StatusCodes.Status200OK).Invoke;
        await middleware.InvokeAsync(Routed("GET", "/api/made-up/{id}"));

        Assert.Equal([LogLevel.Error, LogLevel.Warning, LogLevel.Information], Levels());
        Assert.Equal(("3", "1"), (Said()[^1].Only("Failed"), Said()[^1].Only("NotWrittenDown")));
    }

    [Fact(DisplayName = "a failure on a route past the bound of what is remembered is an error every time, because no exception is to be lost to the bound")]
    public async Task AFailureOnARoutePastTheBoundIsAnErrorEveryTime()
    {
        UnhandledFailureMiddleware middleware = Middleware(_ => throw new InvalidOperationException("made up"));

        for (int route = 0; route < UnhandledFailureMiddleware.MostRoutesRemembered; route++)
        {
            await middleware.InvokeAsync(Routed("GET", $"/api/made-up/{route}"));
        }

        await middleware.InvokeAsync(Routed("GET", "/api/made-up/one-too-many"));
        await middleware.InvokeAsync(Routed("GET", "/api/made-up/one-too-many"));
        await middleware.InvokeAsync(Routed("GET", "/api/made-up/0"));

        Assert.Equal(
            [LogLevel.Error, LogLevel.Error, LogLevel.Debug],
            Levels().Skip(UnhandledFailureMiddleware.MostRoutesRemembered));
    }

    [Fact(DisplayName = "no more kinds of failure are remembered for a route than the bound; past it the memory of that route starts over and a new kind is still an error")]
    public async Task NoMoreKindsAreRememberedForARouteThanTheBound()
    {
        Exception[] kinds =
        [
            new InvalidOperationException("made up"),
            new IOException("made up"),
            new TimeoutException("made up"),
            new FormatException("made up"),
            new NotSupportedException("made up"),
            new ArgumentException("made up"),
            new InvalidCastException("made up"),
            new ArithmeticException("made up"),
            new KeyNotFoundException("made up"),
        ];
        Exception thrown = kinds[0];
        UnhandledFailureMiddleware middleware = Middleware(_ => throw thrown);

        Assert.Equal(FailingRoutes.MostKindsRememberedForARoute + 1, kinds.Length);

        foreach (Exception kind in kinds)
        {
            thrown = kind;
            await middleware.InvokeAsync(Routed("GET", "/api/made-up/{id}"));
        }

        await middleware.InvokeAsync(Routed("GET", "/api/made-up/{id}"));
        thrown = kinds[0];
        await middleware.InvokeAsync(Routed("GET", "/api/made-up/{id}"));

        Assert.Equal(
            [.. Enumerable.Repeat(LogLevel.Error, kinds.Length), LogLevel.Debug, LogLevel.Error],
            Levels());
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
