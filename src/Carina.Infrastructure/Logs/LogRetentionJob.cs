using Carina.Domain.Logs;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Carina.Infrastructure.Logs;

public sealed class LogRetentionJob(
    IServiceScopeFactory scopes,
    TimeProvider clock,
    ILogger<LogRetentionJob> logger) : BackgroundService
{
    public static TimeSpan BetweenRounds { get; } = TimeSpan.FromHours(1);

    public async Task ForgetOnceAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using AsyncServiceScope scope = scopes.CreateAsyncScope();
            int forgotten = await scope.ServiceProvider
                .GetRequiredService<LogRetentionDomainService>()
                .ForgetExpiredAsync(cancellationToken);

            if (forgotten > 0)
            {
                logger.LogInformation("{Forgotten} log line(s) older than the days they are kept were forgotten.", forgotten);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception failure)
        {
            logger.LogError(failure, "Log lines older than the days they are kept could not be forgotten; the next round is unaffected.");
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        do
        {
            await ForgetOnceAsync(stoppingToken);
        }
        while (await WaitAsync(stoppingToken));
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
