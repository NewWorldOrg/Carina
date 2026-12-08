using Carina.Domain.Quality;
using Carina.Infrastructure.Hosting;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Carina.Infrastructure.Quality;

public sealed class QualitySignalRollupJob(
    IServiceScopeFactory scopes,
    QualitySignalSettings settings,
    TimeProvider clock,
    ILogger<QualitySignalRollupJob> logger) : BackgroundService
{
    private readonly JobRounds rounds = new(logger, clock, "A signal rollup");

    private readonly JobRounds scores = new(logger, clock, "Writing back what each candidate channel measured");

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        TimeSpan waiting = settings.BeforeFirstRollup;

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

            waiting = settings.BetweenRollups;

            if (await rounds.RunAsync(async () => Report(await SweepAsync(stoppingToken)), stoppingToken) is RoundEnd.Stopped)
            {
                break;
            }

            if (await scores.RunAsync(async () => Report(await ScoreAsync(stoppingToken)), stoppingToken) is RoundEnd.Stopped)
            {
                break;
            }
        }
    }

    private async Task<QualitySignalSweep> SweepAsync(CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = scopes.CreateAsyncScope();

        return await scope.ServiceProvider.GetRequiredService<QualitySignalRollupRound>().RunAsync(cancellationToken);
    }

    private async Task<int> ScoreAsync(CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = scopes.CreateAsyncScope();

        return await scope.ServiceProvider.GetRequiredService<CandidateScoreRound>().RunAsync(cancellationToken);
    }

    private void Report(QualitySignalSweep sweep)
    {
        if (sweep.Rolled is 0 && sweep.SamplesForgotten is 0 && sweep.WindowsForgotten is 0)
        {
            return;
        }

        logger.LogDebug(
            "A signal rollup wrote {Rolled} window(s), let go of {Samples} sample(s) that had been rolled up "
            + "and {Windows} window(s) past their retention.",
            sweep.Rolled,
            sweep.SamplesForgotten,
            sweep.WindowsForgotten);
    }

    private void Report(int scored)
        => logger.LogDebug("Wrote back a score for {Scored} candidate channel(s).", scored);
}
