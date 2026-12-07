using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Carina.Infrastructure.Segments;

public sealed class LowestPriorityCheck(LowestPriorityScheduler scheduler, ILogger<LowestPriorityCheck> logger) : BackgroundService
{
    public void Tell(int? lowered)
    {
        if (lowered is not null)
        {
            logger.LogDebug("The thread for detection and learning runs at nice {Nice}.", lowered);

            return;
        }

        logger.LogWarning(
            "The thread for detection and learning could not be lowered to nice {Nice}; it runs at the ordinary priority.",
            LowestPriorityScheduler.LowestNice);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        => Tell(await scheduler.Lowered.WaitAsync(stoppingToken));
}
