using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Carina.Infrastructure.Segments;

public sealed class LowestPriorityCheck(LowestPriorityScheduler scheduler, ILogger<LowestPriorityCheck> logger) : BackgroundService
{
    public void Tell(ThreadLowering lowered)
    {
        ArgumentNullException.ThrowIfNull(lowered);

        if (lowered.Nice is { } nice)
        {
            logger.LogDebug("The thread for detection and learning runs at nice {Nice}.", nice);

            return;
        }

        logger.LogWarning(
            lowered.Cause,
            "The thread for detection and learning could not be lowered to nice {Nice}; it runs at the ordinary priority: {Reason}",
            LowestPriorityScheduler.LowestNice,
            lowered.Reason);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        => Tell(await scheduler.Lowered.WaitAsync(stoppingToken));
}
