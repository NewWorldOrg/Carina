using Carina.Infrastructure.Logs;

namespace Carina.Api.Common;

public sealed class ProcessRecord(ILogger<ProcessRecord> logger, LogLineWriterJob storedLog) : IHostedLifecycleService
{
    public const string EndingOnAnException = "The process is ending on an exception nothing caught.";

    public const string NotInTheStoredLog = "The line above did not reach the stored log.";

    private int saidItIsStopping;

    public TextWriter StandardError { get; init; } = Console.Error;

    public TimeSpan LongestWaitForTheStoredLog { get; init; } = TimeSpan.FromSeconds(2);

    public static string Version { get; } = DeclaredVersion.Of(typeof(ProcessRecord).Assembly);

    public Task StartingAsync(CancellationToken cancellationToken)
    {
        TaskScheduler.UnobservedTaskException += NothingAwaited;
        AppDomain.CurrentDomain.UnhandledException += NothingCaught;

        return Task.CompletedTask;
    }

    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StartedAsync(CancellationToken cancellationToken)
    {
        logger.LogInformation("Carina {Version} started.", Version);

        return Task.CompletedTask;
    }

    public Task StoppingAsync(CancellationToken cancellationToken)
    {
        if (Interlocked.Exchange(ref saidItIsStopping, 1) is 0)
        {
            logger.LogInformation("Carina {Version} is stopping.", Version);
        }

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StoppedAsync(CancellationToken cancellationToken)
    {
        TaskScheduler.UnobservedTaskException -= NothingAwaited;
        AppDomain.CurrentDomain.UnhandledException -= NothingCaught;

        return Task.CompletedTask;
    }

    public void NothingAwaited(object? sender, UnobservedTaskExceptionEventArgs happened)
    {
        ArgumentNullException.ThrowIfNull(happened);

        logger.LogError(happened.Exception, "A task failed and nothing awaited it.");
    }

    public void NothingCaught(object sender, UnhandledExceptionEventArgs happened)
    {
        ArgumentNullException.ThrowIfNull(happened);

        if (happened.IsTerminating)
        {
            StandardError.WriteLine($"{EndingOnAnException}{Environment.NewLine}{happened.ExceptionObject}");
        }

        logger.LogCritical(happened.ExceptionObject as Exception, EndingOnAnException);

        if (happened.IsTerminating && !storedLog.WriteHeldWithin(LongestWaitForTheStoredLog))
        {
            StandardError.WriteLine(NotInTheStoredLog);
        }
    }
}
