using Carina.Domain.Quality;
using Carina.Infrastructure.Hosting;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Carina.Infrastructure.Quality;

public sealed class SignalSampleJob(
    IServiceScopeFactory scopes,
    QualitySignalSettings settings,
    TimeProvider clock,
    ILogger<SignalSampleJob> logger) : BackgroundService
{
    private readonly JobRounds rounds = new(logger, clock, "A round of signal sampling");

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        TimeSpan waiting = settings.BeforeFirstSample;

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

            waiting = settings.BetweenSamples;

            if (await rounds.RunAsync(() => TakeAsync(stoppingToken), stoppingToken) is RoundEnd.Stopped)
            {
                break;
            }
        }
    }

    private async Task TakeAsync(CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = scopes.CreateAsyncScope();

        await scope.ServiceProvider.GetRequiredService<SignalSampleRound>().TakeAsync(cancellationToken);
    }
}
