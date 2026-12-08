using Carina.Domain.Encodings;
using Carina.Infrastructure.Hosting;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Carina.Infrastructure.Encodings;

public sealed class EncodeIntakeJob(
    IServiceScopeFactory scopes,
    EncodeSettings settings,
    TimeProvider clock,
    ILogger<EncodeIntakeJob> logger) : BackgroundService
{
    private readonly JobRounds rounds = new(logger, clock, "A look for recordings to encode");

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        bool told = false;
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

            if (await rounds.RunAsync(async () => told = Told(await TakeAsync(stoppingToken), told), stoppingToken) is RoundEnd.Stopped)
            {
                break;
            }
        }
    }

    private bool Told(EncodeIntake took, bool alreadyTold)
    {
        if (!took.Automatically && !alreadyTold)
        {
            logger.LogInformation(
                "A recording that ends is not being queued for encoding, because the auto-run is turned off.");
        }

        return !took.Automatically;
    }

    private async Task<EncodeIntake> TakeAsync(CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = scopes.CreateAsyncScope();

        return await scope.ServiceProvider.GetRequiredService<EncodeIntakeRound>().TakeAsync(cancellationToken);
    }
}
