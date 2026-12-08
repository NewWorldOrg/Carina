using Carina.Domain.Logs;
using Carina.Infrastructure.Hosting;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Carina.Infrastructure.Logs;

public sealed class LogRetentionJob(
    IServiceScopeFactory scopes,
    TimeProvider clock,
    ILogger<LogRetentionJob> logger) : BackgroundService
{
    private readonly JobRounds rounds = new(logger, clock, "Forgetting the log lines older than the days they are kept");

    public static TimeSpan BetweenRounds { get; } = TimeSpan.FromHours(1);

    public async Task ForgetOnceAsync(CancellationToken cancellationToken)
        => await rounds.RunAsync(() => ForgetAsync(cancellationToken), cancellationToken);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        do
        {
            await ForgetOnceAsync(stoppingToken);
        }
        while (await WaitAsync(stoppingToken));
    }

    private async Task ForgetAsync(CancellationToken cancellationToken)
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
