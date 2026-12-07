using System.Runtime.CompilerServices;

using Carina.Api.Common;
using Carina.Api.Tests.Support;
using Carina.TestSupport;

using Microsoft.Extensions.Logging;

namespace Carina.Api.Tests.Unit.App.Common;

[Trait("Category", "Unit")]
public sealed class ProcessRecordTests
{
    private readonly RecordedStartup heard = new();

    [Fact(DisplayName = "the version that started is said once the application has started")]
    public async Task TheVersionThatStartedIsSaid()
    {
        await Record().StartedAsync(CancellationToken.None);

        SaidLine line = Assert.Single(heard.By<ProcessRecord>());
        Assert.Equal(
            (LogLevel.Information, $"Carina {ProcessRecord.Version} started.", string.Empty),
            (line.Level, line.Text, line.Thrown));
        Assert.Equal(DeclaredVersion.Of(typeof(Program).Assembly), line.Only("Version"));
    }

    [Fact(DisplayName = "the version that is stopping is said as the application begins to stop")]
    public async Task TheVersionThatIsStoppingIsSaid()
    {
        await Record().StoppingAsync(CancellationToken.None);

        SaidLine line = Assert.Single(heard.By<ProcessRecord>());
        Assert.Equal(
            (LogLevel.Information, $"Carina {ProcessRecord.Version} is stopping.", string.Empty),
            (line.Level, line.Text, line.Thrown));
    }

    [Fact(DisplayName = "a host that is stopped twice says it is stopping once")]
    public async Task AHostStoppedTwiceSaysItIsStoppingOnce()
    {
        ProcessRecord record = Record();

        await record.StoppingAsync(CancellationToken.None);
        await record.StoppingAsync(CancellationToken.None);

        Assert.Single(heard.By<ProcessRecord>());
    }

    [Fact(DisplayName = "starting and stopping themselves say nothing")]
    public async Task StartingAndStoppingThemselvesSayNothing()
    {
        ProcessRecord record = Record();

        await record.StartingAsync(CancellationToken.None);
        await record.StartAsync(CancellationToken.None);
        await record.StopAsync(CancellationToken.None);
        await record.StoppedAsync(CancellationToken.None);

        Assert.Empty(heard.By<ProcessRecord>());
    }

    [Fact(DisplayName = "a task that failed with nothing awaiting it is an error that carries the exception")]
    public void ATaskNothingAwaitedIsAnErrorWithItsException()
    {
        AggregateException failure = new(new InvalidOperationException("the made-up task fell over"));

        Record().NothingAwaited(this, new UnobservedTaskExceptionEventArgs(failure));

        SaidLine line = Assert.Single(heard.By<ProcessRecord>());
        Assert.Equal(
            (LogLevel.Error, "A task failed and nothing awaited it.", failure.ToString()),
            (line.Level, line.Text, line.Thrown));
    }

    [Fact(DisplayName = "an exception nothing caught is critical and carries the exception")]
    public void AnExceptionNothingCaughtIsCriticalWithItsException()
    {
        InvalidOperationException failure = new("the made-up thread fell over");

        Record().NothingCaught(this, new UnhandledExceptionEventArgs(failure, isTerminating: true));

        SaidLine line = Assert.Single(heard.By<ProcessRecord>());
        Assert.Equal(
            (LogLevel.Critical, "The process is ending on an exception nothing caught.", failure.ToString()),
            (line.Level, line.Text, line.Thrown));
    }

    [Fact(DisplayName = "between starting and stopped, a task that fails with nothing awaiting it is heard from the runtime itself")]
    public async Task BetweenStartingAndStoppedAnUnawaitedFailureIsHeardFromTheRuntime()
    {
        const string mark = "made-up failure nobody awaits, heard between starting and stopped";
        ProcessRecord record = Record();
        await record.StartingAsync(CancellationToken.None);

        try
        {
            await Eventually.Happens(
                () =>
                {
                    LeaveAFailedTaskBehind(mark);
                    GC.Collect();
                    GC.WaitForPendingFinalizers();

                    return heard.By<ProcessRecord>(LogLevel.Error).Any(line => line.Thrown.Contains(mark, StringComparison.Ordinal));
                },
                "the failure nobody awaited was never heard");
        }
        finally
        {
            await record.StoppedAsync(CancellationToken.None);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void LeaveAFailedTaskBehind(string mark)
        => _ = Task.FromException(new InvalidOperationException(mark));

    private ProcessRecord Record() => new(heard.For<ProcessRecord>());
}
