using Carina.Domain.Notifications;
using Carina.Infrastructure.Hosting;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Carina.Infrastructure.Notifications;

public sealed class NotificationIntakeJob(
    IServiceScopeFactory scopes,
    NotificationIntakeSettings settings,
    TimeProvider clock,
    ILogger<NotificationIntakeJob> logger) : BackgroundService
{
    private readonly JobRounds happenings = new(logger, clock, "A look for what to give notice of");

    private readonly JobRounds programmes = new(logger, clock, "A look for programmes that were asked to be told of");

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        TimeSpan waiting = settings.BeforeFirstLook;

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(waiting, clock, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            waiting = settings.BetweenLooks;

            await happenings.RunAsync(
                () => LookAsync(provider => provider.GetRequiredService<NotificationIntakeRound>().TakeAsync(stoppingToken)),
                stoppingToken);
            await programmes.RunAsync(
                () => LookAsync(provider => provider.GetRequiredService<ProgrammeWatchRound>().TakeAsync(stoppingToken)),
                stoppingToken);
        }
    }

    private async Task LookAsync(Func<IServiceProvider, Task<NotificationIntake>> take)
    {
        await using AsyncServiceScope scope = scopes.CreateAsyncScope();
        NotificationIntake took = await take(scope.ServiceProvider);

        if (took.Taken > 0)
        {
            logger.LogInformation(
                "Took {Taken} notice(s) and queued {Queued} delivery(ies).",
                took.Taken,
                took.Queued);
        }
    }
}
