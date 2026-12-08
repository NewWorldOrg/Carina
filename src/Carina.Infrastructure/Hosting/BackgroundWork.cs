using Microsoft.Extensions.Logging;

namespace Carina.Infrastructure.Hosting;

public static class BackgroundWork
{
    public static Task Start(
        ILogger logger,
        CancellationToken stopsTheWork,
        Func<Task> work,
        string failed,
        params object?[] about)
    {
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(work);
        ArgumentNullException.ThrowIfNull(failed);
        ArgumentNullException.ThrowIfNull(about);

        int holes = LineHoles.In(failed);

        if (holes != about.Length)
        {
            throw new ArgumentException(
                $"The line has {holes} hole(s) and {about.Length} value(s) were handed in: {failed}",
                nameof(about));
        }

        return Task.Run(() => RunAsync(logger, stopsTheWork, work, failed, about), CancellationToken.None);
    }

    private static async Task RunAsync(
        ILogger logger,
        CancellationToken stopsTheWork,
        Func<Task> work,
        string failed,
        object?[] about)
    {
        try
        {
            await work();
        }
        catch (OperationCanceledException) when (stopsTheWork.IsCancellationRequested)
        {
        }
        catch (Exception failure)
        {
            logger.Log(LogLevel.Error, failure, failed, about);
        }
    }
}
