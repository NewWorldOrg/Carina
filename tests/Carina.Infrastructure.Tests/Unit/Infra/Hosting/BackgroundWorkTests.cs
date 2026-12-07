using Carina.Infrastructure.Hosting;
using Carina.Infrastructure.Tests.Fixtures.Thumbnails;

using Microsoft.Extensions.Logging;

namespace Carina.Infrastructure.Tests.Unit.Infra.Hosting;

[Trait("Category", "Unit")]
public sealed class BackgroundWorkTests
{
    private const string Recording = "0123456789abcdef0123456789abcdef";

    private const string Failed = "Following recording {Recording} failed; it is followed again at the next round.";

    private readonly HeardOf<BackgroundWorkTests> heard = new();

    [Fact(DisplayName = "work that fails leaves one error with the exception and the values it was started with, and the task handed back does not fault")]
    public async Task WorkThatFailsLeavesOneErrorWithItsException()
    {
        InvalidOperationException failure = new("the made-up work fell over");

        Task started = BackgroundWork.Start(heard, CancellationToken.None, () => Task.FromException(failure), Failed, Recording);
        await started;

        HeardLine line = Assert.Single(heard.Lines);
        Assert.Equal(
            (LogLevel.Error, $"Following recording {Recording} failed; it is followed again at the next round.", failure),
            (line.Level, line.Text, line.Thrown));
        Assert.Equal(Recording, line.Only("Recording"));
        Assert.True(started.IsCompletedSuccessfully);
    }

    [Fact(DisplayName = "work that throws before its first wait is reported the same way, and starting it does not throw")]
    public async Task WorkThatThrowsBeforeItsFirstWaitIsReportedTheSameWay()
    {
        InvalidOperationException failure = new("the made-up work never got going");

        await BackgroundWork.Start(heard, CancellationToken.None, () => throw failure, Failed, Recording);

        HeardLine line = Assert.Single(heard.Lines);
        Assert.Equal((LogLevel.Error, failure), (line.Level, line.Thrown));
    }

    [Fact(DisplayName = "work that is stopped through the token it was started with leaves no line, whatever that token belongs to")]
    public async Task WorkStoppedThroughItsOwnTokenLeavesNoLine()
    {
        using CancellationTokenSource theApplicationStops = new();
        using CancellationTokenSource theViewerLeaves = new();
        TaskCompletionSource running = new(TaskCreationOptions.RunContinuationsAsynchronously);

        Task started = BackgroundWork.Start(
            heard,
            theViewerLeaves.Token,
            async () =>
            {
                running.SetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, theViewerLeaves.Token);
            },
            Failed,
            Recording);
        await running.Task;
        await theViewerLeaves.CancelAsync();
        await started;

        Assert.Empty(heard.Lines);
        Assert.True(started.IsCompletedSuccessfully);
        Assert.False(theApplicationStops.IsCancellationRequested);
    }

    [Fact(DisplayName = "work started with a token linked to the application's leaves no line when the application stops")]
    public async Task WorkStartedWithALinkedTokenLeavesNoLineWhenTheApplicationStops()
    {
        using CancellationTokenSource theApplicationStops = new();
        using CancellationTokenSource theRecordingEnds = new();
        using CancellationTokenSource either = CancellationTokenSource.CreateLinkedTokenSource(
            theApplicationStops.Token,
            theRecordingEnds.Token);
        TaskCompletionSource running = new(TaskCreationOptions.RunContinuationsAsynchronously);

        Task started = BackgroundWork.Start(
            heard,
            either.Token,
            async () =>
            {
                running.SetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, either.Token);
            },
            Failed,
            Recording);
        await running.Task;
        await theApplicationStops.CancelAsync();
        await started;

        Assert.Empty(heard.Lines);
        Assert.True(started.IsCompletedSuccessfully);
    }

    [Fact(DisplayName = "a cancellation that did not come through the token the work was started with is a failure like any other")]
    public async Task ACancellationThatDidNotComeThroughItsOwnTokenIsAFailure()
    {
        using CancellationTokenSource stopsTheWork = new();
        using CancellationTokenSource other = new();
        await other.CancelAsync();

        await BackgroundWork.Start(heard, stopsTheWork.Token, () => Task.FromCanceled(other.Token), Failed, Recording);

        HeardLine line = Assert.Single(heard.Lines);
        Assert.Equal(LogLevel.Error, line.Level);
        Assert.IsType<OperationCanceledException>(line.Thrown, exactMatch: false);
    }

    [Theory(DisplayName = "starting work with a different number of values than the line has holes is refused there and then, and the work is not started")]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    public void StartingWithADifferentNumberOfValuesThanHolesIsRefused(int values)
    {
        const string twoHoles = "Following recording {Recording} for job {Job} failed.";
        bool ran = false;
        object?[] about = [.. Enumerable.Repeat<object?>(Recording, values)];

        Func<Task> work = () =>
        {
            ran = true;

            return Task.CompletedTask;
        };

        ArgumentException refused = Assert.Throws<ArgumentException>(
            () => { _ = BackgroundWork.Start(heard, CancellationToken.None, work, twoHoles, about); });

        Assert.Equal("about", refused.ParamName);
        Assert.Contains($"2 hole(s) and {values} value(s)", refused.Message, StringComparison.Ordinal);
        Assert.False(ran);
        Assert.Empty(heard.Lines);
    }

    [Fact(DisplayName = "braces written twice are text, not a hole")]
    public async Task BracesWrittenTwiceAreNotAHole()
    {
        InvalidOperationException failure = new("the made-up work fell over");

        await BackgroundWork.Start(
            heard,
            CancellationToken.None,
            () => Task.FromException(failure),
            "The made-up work {{as it is called}} on recording {Recording} failed.",
            Recording);

        HeardLine line = Assert.Single(heard.Lines);
        Assert.Equal(
            (LogLevel.Error, $"The made-up work {{as it is called}} on recording {Recording} failed.", failure),
            (line.Level, line.Text, line.Thrown));
    }

    [Fact(DisplayName = "a line without holes takes no values")]
    public async Task ALineWithoutHolesTakesNoValues()
    {
        InvalidOperationException failure = new("the made-up work fell over");

        await BackgroundWork.Start(heard, CancellationToken.None, () => Task.FromException(failure), "The made-up work failed.");

        HeardLine line = Assert.Single(heard.Lines);
        Assert.Equal((LogLevel.Error, "The made-up work failed.", failure), (line.Level, line.Text, line.Thrown));
    }

    [Fact(DisplayName = "work that ends by itself leaves no line")]
    public async Task WorkThatEndsByItselfLeavesNoLine()
    {
        await BackgroundWork.Start(heard, CancellationToken.None, () => Task.CompletedTask, Failed, Recording);

        Assert.Empty(heard.Lines);
    }

    [Fact(DisplayName = "starting work does not wait for it")]
    public async Task StartingWorkDoesNotWaitForIt()
    {
        TaskCompletionSource gate = new(TaskCreationOptions.RunContinuationsAsynchronously);

        Task started = BackgroundWork.Start(heard, CancellationToken.None, () => gate.Task, Failed, Recording);

        Assert.False(started.IsCompleted);

        gate.SetResult();
        await started;
    }
}
