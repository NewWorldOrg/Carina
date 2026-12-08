using Carina.Domain.Logs;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

using SaidLevel = Microsoft.Extensions.Logging.LogLevel;

namespace Carina.Infrastructure.Logs;

public sealed class DriverLogReadingJob(
    IServiceScopeFactory scopes,
    DriverLogReadability readability,
    TimeProvider clock,
    ILogger<DriverLogReadingJob> logger) : BackgroundService
{
    private bool failing;

    private string? notHandedOver;

    public static TimeSpan BetweenRounds { get; } = TimeSpan.FromSeconds(5);

    public async Task ReadOnceAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using AsyncServiceScope scope = scopes.CreateAsyncScope();
            DriverLogReading reading = await scope.ServiceProvider
                .GetRequiredService<DriverLogDomainService>()
                .ReadAsync(cancellationToken);

            readability.Record(reading);
            KeptAgain();
            Told(reading);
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

    private void Told(DriverLogReading reading)
    {
        if (reading.NotHandedOverAs is { } outcome)
        {
            string standing = $"{outcome}|{reading.Reason}";
            bool news = !string.Equals(notHandedOver, standing, StringComparison.Ordinal);

            notHandedOver = standing;
            logger.Log(
                news ? SaidLevel.Warning : SaidLevel.Debug,
                news ? reading.Cause : null,
                "The driver did not hand over its log lines ({Outcome}: {Reason}); they are not in the log until it "
                + "does, and it is asked again every {Seconds} seconds.",
                outcome,
                reading.Reason ?? "it answered without saying why",
                BetweenRounds.TotalSeconds);

            return;
        }

        if (!reading.Readable || notHandedOver is null)
        {
            return;
        }

        notHandedOver = null;
        logger.LogInformation("The driver hands over its log lines again.");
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
