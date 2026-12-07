using Microsoft.Extensions.Logging;

namespace Carina.Infrastructure.Hosting;

public static class BackgroundWork
{
    public static Task Start(
        ILogger logger,
        CancellationToken stopping,
        Func<Task> work,
        string failed,
        params object?[] about)
    {
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(work);
        ArgumentNullException.ThrowIfNull(failed);

        return Task.Run(() => RunAsync(logger, stopping, work, failed, about), CancellationToken.None);
    }

    private static async Task RunAsync(
        ILogger logger,
        CancellationToken stopping,
        Func<Task> work,
        string failed,
        object?[] about)
    {
        try
        {
            await work();
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested)
        {
        }
        catch (Exception failure)
        {
            logger.Log(LogLevel.Error, failure, failed, about);
        }
    }
}
