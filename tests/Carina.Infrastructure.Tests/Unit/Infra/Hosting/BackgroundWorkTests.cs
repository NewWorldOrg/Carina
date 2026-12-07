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

    [Fact(DisplayName = "work that is cancelled as the application stops leaves no line")]
    public async Task WorkCancelledAsTheApplicationStopsLeavesNoLine()
    {
        using CancellationTokenSource stopping = new();
        TaskCompletionSource running = new(TaskCreationOptions.RunContinuationsAsynchronously);

        Task started = BackgroundWork.Start(
            heard,
            stopping.Token,
            async () =>
            {
                running.SetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, stopping.Token);
            },
            Failed,
            Recording);
        await running.Task;
        await stopping.CancelAsync();
        await started;

        Assert.Empty(heard.Lines);
        Assert.True(started.IsCompletedSuccessfully);
    }

    [Fact(DisplayName = "a cancellation that is not the application stopping is a failure like any other")]
    public async Task ACancellationThatIsNotTheApplicationStoppingIsAFailure()
    {
        using CancellationTokenSource stopping = new();
        using CancellationTokenSource other = new();
        await other.CancelAsync();

        await BackgroundWork.Start(heard, stopping.Token, () => Task.FromCanceled(other.Token), Failed, Recording);

        HeardLine line = Assert.Single(heard.Lines);
        Assert.Equal(LogLevel.Error, line.Level);
        Assert.IsType<OperationCanceledException>(line.Thrown, exactMatch: false);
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
