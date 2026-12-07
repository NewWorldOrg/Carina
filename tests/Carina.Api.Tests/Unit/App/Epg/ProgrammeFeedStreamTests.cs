using Carina.Api.Events;
using Carina.Api.Services;
using Carina.Api.Tests.Support;
using Carina.Domain.Base;
using Carina.Domain.Programmes;
using Carina.TestSupport;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Net.Http.Headers;

namespace Carina.Api.Tests.Unit.App.Epg;

[Trait("Category", "Unit")]
public sealed class ProgrammeFeedStreamTests
{
    private static readonly ProgrammeFeedSettings OneAtATime = new()
    {
        ConcurrentReaders = 1,
        StatementTimeout = TimeSpan.FromSeconds(20),
    };

    private readonly RecordedStartup said = new();

    [Fact]
    public async Task AFeedAskedForWhileEveryPlaceIsTakenIsToldToComeBackLater()
    {
        var readers = new ProgrammeFeedReaders(OneAtATime);
        DefaultHttpContext context = Asking();

        Assert.True(readers.TryTake(out IDisposable? held));

        await ProgrammeFeedStream.Invoke(context, Feed(new UnboundedReads()), readers, Record());

        Assert.Equal(StatusCodes.Status429TooManyRequests, context.Response.StatusCode);
        Assert.Equal("1", context.Response.Headers[HeaderNames.RetryAfter].ToString());
        Assert.Contains(
            "carries 1 bulk programme feed readers at a time and they are all taken",
            Said(context),
            StringComparison.Ordinal);

        held.Dispose();
    }

    [Fact]
    public async Task AFeedThatWasHandedOverGivesItsPlaceBack()
    {
        var readers = new ProgrammeFeedReaders(OneAtATime);

        await ProgrammeFeedStream.Invoke(Asking(), Feed(new UnboundedReads()), readers, Record());

        Assert.Equal(1, readers.Free);
    }

    [Fact]
    public async Task AFeedWhoseReaderWentAwayGivesItsPlaceBack()
    {
        var readers = new ProgrammeFeedReaders(OneAtATime);

        await Assert.ThrowsAsync<OperationCanceledException>(() => ProgrammeFeedStream.Invoke(
            Asking(),
            Feed(new ReadsThatBreakOff(new OperationCanceledException())),
            readers,
            Record()));

        Assert.Equal(1, readers.Free);
    }

    [Fact]
    public async Task AStatementThatRanOutOfTimeEndsTheFeedBeforeAnythingIsSent()
    {
        var readers = new ProgrammeFeedReaders(OneAtATime);
        DefaultHttpContext context = Asking("2:40");

        await ProgrammeFeedStream.Invoke(
            context,
            Feed(new ReadsThatBreakOff(new ReadTookTooLongException(TimeSpan.FromSeconds(20)))),
            readers,
            Record());

        Assert.Equal(StatusCodes.Status503ServiceUnavailable, context.Response.StatusCode);
        Assert.Equal("20", context.Response.Headers[HeaderNames.RetryAfter].ToString());
        Assert.Equal("2:40", context.Response.Headers[ProgrammeFeedStream.CursorHeader].ToString());
        Assert.Contains("ask again from the cursor", Said(context), StringComparison.Ordinal);
        Assert.Equal(1, readers.Free);
    }

    [Fact]
    public async Task AStatementThatRanOutOfTimeWithNoCursorAskedForNamesNoneToResumeFrom()
    {
        DefaultHttpContext context = Asking();

        await ProgrammeFeedStream.Invoke(
            context,
            Feed(new ReadsThatBreakOff(new ReadTookTooLongException(TimeSpan.FromSeconds(20)))),
            new ProgrammeFeedReaders(OneAtATime),
            Record());

        Assert.Equal(StatusCodes.Status503ServiceUnavailable, context.Response.StatusCode);
        Assert.False(context.Response.Headers.ContainsKey(ProgrammeFeedStream.CursorHeader));
        Assert.Contains("ask again from the beginning", Said(context), StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheReadIsGivenTheTimeOneStatementIsAllowed()
    {
        var counted = new UnboundedReads();

        await ProgrammeFeedStream.Invoke(Asking(), Feed(counted), new ProgrammeFeedReaders(OneAtATime), Record());

        Assert.Equal(TimeSpan.FromSeconds(20), counted.Patience);
    }

    [Fact]
    public async Task ReadersTurnedAwayLeaveOneWarningAndOneLineWhenAReaderIsSeatedAgain()
    {
        var readers = new ProgrammeFeedReaders(OneAtATime);
        EventStreamRecord record = Record();

        Assert.True(readers.TryTake(out IDisposable? held));

        await ProgrammeFeedStream.Invoke(Asking(), Feed(new UnboundedReads()), readers, record);
        await ProgrammeFeedStream.Invoke(Asking(), Feed(new UnboundedReads()), readers, record);

        SaidLine told = Assert.Single(said.Everything);

        Assert.Equal(LogLevel.Warning, told.Level);
        Assert.Equal("1", told.Only("Limit"));

        held.Dispose();

        await ProgrammeFeedStream.Invoke(Asking(), Feed(new UnboundedReads()), readers, record);

        Assert.Equal([LogLevel.Warning, LogLevel.Information], said.Everything.Select(line => line.Level));
        Assert.Equal("2", said.Everything[1].Only("TurnedAway"));
    }

    [Fact]
    public async Task StatementsThatRanOutOfTimeLeaveOneWarningCarryingWhatWasThrownAndOneLineWhenAReadIsAnsweredAgain()
    {
        var readers = new ProgrammeFeedReaders(OneAtATime);
        EventStreamRecord record = Record();
        ProgrammeFeedService breaking = Feed(new ReadsThatBreakOff(new ReadTookTooLongException(TimeSpan.FromSeconds(20))));

        await ProgrammeFeedStream.Invoke(Asking(), breaking, readers, record);
        await ProgrammeFeedStream.Invoke(Asking(), breaking, readers, record);

        SaidLine told = Assert.Single(said.Everything);

        Assert.Equal(LogLevel.Warning, told.Level);
        Assert.Equal("20", told.Only("StatementTimeoutSeconds"));
        Assert.Contains(nameof(ReadTookTooLongException), told.Thrown, StringComparison.Ordinal);

        await ProgrammeFeedStream.Invoke(Asking(), Feed(new UnboundedReads()), readers, record);

        Assert.Equal([LogLevel.Warning, LogLevel.Information], said.Everything.Select(line => line.Level));
        Assert.Equal("2", said.Everything[1].Only("StoppedShort"));
    }

    [Fact]
    public async Task AFeedReadInTimeFromTheStartLeavesNoLine()
    {
        await ProgrammeFeedStream.Invoke(Asking(), Feed(new UnboundedReads()), new ProgrammeFeedReaders(OneAtATime), Record());

        Assert.Empty(said.Everything);
    }

    private EventStreamRecord Record() => new(said.For<EventStreamRecord>());

    private static ProgrammeFeedService Feed(IBoundedRead reads)
        => new(new HeldProgrammes(), new HeldEpochs(), reads, OneAtATime, TimeProvider.System);

    private static DefaultHttpContext Asking(string? cursor = null)
    {
        var context = new DefaultHttpContext();
        context.Response.Body = new MemoryStream();

        if (cursor is not null)
        {
            context.Request.QueryString = new QueryString($"?cursor={cursor}");
        }

        return context;
    }

    private static string Said(HttpContext context)
    {
        context.Response.Body.Position = 0;

        using var reading = new StreamReader(context.Response.Body, System.Text.Encoding.UTF8, leaveOpen: true);

        return reading.ReadToEnd();
    }

    private sealed class ReadsThatBreakOff(Exception refusal) : IBoundedRead
    {
        public Task<T> NoLongerThanAsync<T>(
            TimeSpan patience,
            Func<CancellationToken, Task<T>> read,
            CancellationToken cancellationToken)
            => Task.FromException<T>(refusal);
    }
}
