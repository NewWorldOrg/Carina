using Carina.Domain.Encodings;
using Carina.Infrastructure.Hosting;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Carina.Infrastructure.Encodings;

public sealed class EncodeQualityJob(
    IServiceScopeFactory scopes,
    EncodeSettings settings,
    EncodeQualityRoom room,
    TimeProvider clock,
    ILogger<EncodeQualityJob> logger) : BackgroundService
{
    private readonly JobRounds rounds = new(logger, clock, "A look at whether the quality of encodes is to be measured");

    public async Task<EncodeQualityLook> LookAsync(CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = scopes.CreateAsyncScope();

        return await scope.ServiceProvider.GetRequiredService<EncodeQualityRound>().LookAsync(cancellationToken);
    }

    public int Sweep()
    {
        int removed = room.Sweep();

        if (removed > 0)
        {
            logger.LogWarning(
                "{Removed} file(s) that a measurement of encode quality left behind when this process last stopped were removed.",
                removed);
        }

        return removed;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        Sweep();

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

            if (await rounds.RunAsync(async () => await LookAsync(stoppingToken), stoppingToken) is RoundEnd.Stopped)
            {
                break;
            }
        }
    }
}
