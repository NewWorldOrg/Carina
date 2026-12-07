using Carina.Domain.Logs;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Carina.Infrastructure.Logs;

public sealed class DriverLogReadingJob(
    IServiceScopeFactory scopes,
    DriverLogReadability readability,
    TimeProvider clock,
    ILogger<DriverLogReadingJob> logger) : BackgroundService
{
    private bool failing;

    public static TimeSpan BetweenRounds { get; } = TimeSpan.FromSeconds(5);

    public async Task ReadOnceAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using AsyncServiceScope scope = scopes.CreateAsyncScope();
            readability.Record(await scope.ServiceProvider
                .GetRequiredService<DriverLogDomainService>()
                .ReadAsync(cancellationToken));
            KeptAgain();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception failure)
        {
            Failed(failure);
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        do
        {
            await ReadOnceAsync(stoppingToken);
        }
        while (await WaitAsync(stoppingToken));
    }

    private void KeptAgain()
    {
        if (!failing)
        {
            return;
        }

        failing = false;
        logger.LogInformation("The driver's log lines are kept again.");
    }

    private void Failed(Exception failure)
    {
        if (failing)
        {
            return;
        }

        failing = true;
        logger.LogWarning(failure, "The driver's log lines could not be kept; they are read again every {Seconds} seconds.", BetweenRounds.TotalSeconds);
    }

    private async Task<bool> WaitAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(BetweenRounds, clock, stoppingToken);

            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }
}
