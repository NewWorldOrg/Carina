using Carina.Domain.Events;
using Carina.Infrastructure.Hosting;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

using Puppis.Contracts;

namespace Carina.Infrastructure.Recordings;

public sealed class RecordingMoveJob(
    IServiceScopeFactory scopes,
    RecordingMoveSettings settings,
    IAppEventPublisher events,
    TimeProvider clock,
    ILogger<RecordingMoveJob> logger) : BackgroundService
{
    private readonly JobRounds rounds = new(logger, clock, "A round of moving recordings between disks");

    public async Task<RecordingMoveRun> TickAsync(CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = scopes.CreateAsyncScope();

        RecordingMoveRun run = await scope.ServiceProvider.GetRequiredService<RecordingMoveRound>().RunAsync(cancellationToken);

        if (run.ChangedSomething)
        {
            events.Signal(AppEventName.Recordings);
        }

        return run;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        TimeSpan waiting = settings.BeforeFirstTick;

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

            waiting = settings.BetweenTicks;

            if (await rounds.RunAsync(() => TickAsync(stoppingToken), stoppingToken) is RoundEnd.Stopped)
            {
                break;
            }
        }
    }
}
