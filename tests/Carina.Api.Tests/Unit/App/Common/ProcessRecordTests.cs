using System.Runtime.CompilerServices;

using Carina.Api.Common;
using Carina.Api.Tests.Support;
using Carina.Domain.Logs;
using Carina.Infrastructure.Logs;
using Carina.TestSupport;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using LineLevel = Carina.Domain.Logs.LogLevel;
using LogLevel = Microsoft.Extensions.Logging.LogLevel;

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

    [Fact(DisplayName = "an exception that ends the process is written to standard error at once and is in the stored log when the handler returns")]
    public void AnExceptionThatEndsTheProcessReachesStandardErrorAndTheStoredLog()
    {
        StoredLog stored = new();
        InvalidOperationException failure = new("the made-up thread fell over");

        stored.Record().NothingCaught(this, new UnhandledExceptionEventArgs(failure, isTerminating: true));

        LogLine kept = Assert.Single(stored.Lines.Held);
        Assert.Equal(
            (LineLevel.Critical, typeof(ProcessRecord).FullName, "The process is ending on an exception nothing caught.", failure.ToString()),
            (kept.Level, kept.Category, kept.Message, kept.Exception));
        Assert.Equal(
            $"The process is ending on an exception nothing caught.{Environment.NewLine}{failure}{Environment.NewLine}",
            stored.StandardError.ToString());
    }

    [Fact(DisplayName = "an exception that ends the process takes the lines held before it into the stored log with it")]
    public void AnExceptionThatEndsTheProcessTakesTheLinesHeldBeforeItWithIt()
    {
        StoredLog stored = new();
        stored.Logger<ProcessRecordTests>().LogWarning("A made-up line said just before the end.");

        stored.Record().NothingCaught(this, new UnhandledExceptionEventArgs(new InvalidOperationException("made up"), isTerminating: true));

        Assert.Equal(
            [(LineLevel.Warning, "A made-up line said just before the end."), (LineLevel.Critical, "The process is ending on an exception nothing caught.")],
            stored.Lines.Held.Select(line => (line.Level, line.Message)));
    }

    [Fact(DisplayName = "when the database is away as the process ends, the handler does not throw, and standard error has the exception and says the stored log does not")]
    public void WhenTheDatabaseIsAwayTheHandlerDoesNotThrowAndStandardErrorSaysSo()
    {
        StoredLog stored = new();
        stored.Lines.Refusing = true;
        InvalidOperationException failure = new("the made-up thread fell over");

        stored.Record().NothingCaught(this, new UnhandledExceptionEventArgs(failure, isTerminating: true));

        Assert.Empty(stored.Lines.Held);
        Assert.Equal(
            $"The process is ending on an exception nothing caught.{Environment.NewLine}{failure}{Environment.NewLine}"
            + $"The line above did not reach the stored log.{Environment.NewLine}",
            stored.StandardError.ToString());
    }

    [Fact(DisplayName = "when the database does not answer as the process ends, the handler returns once the wait it allows itself is over")]
    public void WhenTheDatabaseDoesNotAnswerTheHandlerReturnsOnceItsWaitIsOver()
    {
        StoredLog stored = new(new UnansweringLogLines());
        long began = Environment.TickCount64;

        stored.Record(TimeSpan.FromMilliseconds(300)).NothingCaught(
            this,
            new UnhandledExceptionEventArgs(new InvalidOperationException("made up"), isTerminating: true));

        Assert.InRange(Environment.TickCount64 - began, 0, (long)Eventually.Patience.TotalMilliseconds);
        Assert.EndsWith(
            $"The line above did not reach the stored log.{Environment.NewLine}",
            stored.StandardError.ToString(),
            StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the wait the handler allows itself for the stored log is two seconds")]
    public void TheWaitForTheStoredLogIsTwoSeconds()
        => Assert.Equal(TimeSpan.FromSeconds(2), new StoredLog().Record().LongestWaitForTheStoredLog);

    [Fact(DisplayName = "an exception nothing caught that does not end the process is critical, and nothing is written to standard error or waited for")]
    public void AnExceptionThatDoesNotEndTheProcessIsNotWaitedFor()
    {
        StoredLog stored = new();

        stored.Record().NothingCaught(this, new UnhandledExceptionEventArgs(new InvalidOperationException("made up"), isTerminating: false));

        Assert.Empty(stored.Lines.Held);
        Assert.Equal(1, stored.Buffer.Count);
        Assert.Equal(string.Empty, stored.StandardError.ToString());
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

    private ProcessRecord Record()
        => new(heard.For<ProcessRecord>(), new StoredLog().Writer) { StandardError = TextWriter.Null };

    private sealed class StoredLog
    {
        private readonly ILoggerFactory loggers;

        public StoredLog(ILogLineRepository? store = null)
        {
            ServiceCollection services = new();
            services.AddScoped(_ => store ?? Lines);
            Writer = new LogLineWriterJob(
                services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(),
                Buffer,
                TimeProvider.System,
                NullLogger<LogLineWriterJob>.Instance);
            loggers = LoggerFactory.Create(logging => logging.AddProvider(new LogLineLoggerProvider(Buffer, TimeProvider.System)));
        }

        public LogLineBuffer Buffer { get; } = new();

        public HeldLogLines Lines { get; } = new();

        public StringWriter StandardError { get; } = new();

        public LogLineWriterJob Writer { get; }

        public ILogger<T> Logger<T>() => loggers.CreateLogger<T>();

        public ProcessRecord Record(TimeSpan? longestWait = null)
            => longestWait is { } wait
                ? new(Logger<ProcessRecord>(), Writer) { StandardError = StandardError, LongestWaitForTheStoredLog = wait }
                : new(Logger<ProcessRecord>(), Writer) { StandardError = StandardError };
    }
}
