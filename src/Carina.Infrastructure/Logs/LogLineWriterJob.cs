using Carina.Domain.Logs;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

using LineLevel = Carina.Domain.Logs.LogLevel;

namespace Carina.Infrastructure.Logs;

public sealed class LogLineWriterJob(
    IServiceScopeFactory scopes,
    LogLineBuffer buffer,
    TimeProvider clock,
    ILogger<LogLineWriterJob> logger) : BackgroundService
{
    public const string DroppedLines = "log line(s) were dropped while the database could not be written.";

    private bool refused;

    public static TimeSpan BetweenWrites { get; } = TimeSpan.FromSeconds(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (await WaitAsync(stoppingToken))
        {
            await WriteHeldAsync(stoppingToken);
        }

        await WriteHeldAsync(CancellationToken.None);
    }

    private async Task<bool> WaitAsync(CancellationToken stoppingToken)
    {
        using CancellationTokenSource waiting = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        Task elapsed = Task.Delay(BetweenWrites, clock, waiting.Token);

        await Task.WhenAny(elapsed, refused ? elapsed : buffer.Filled);
        await waiting.CancelAsync();

        return !stoppingToken.IsCancellationRequested;
    }

    private async Task WriteHeldAsync(CancellationToken cancellationToken)
    {
        while (buffer.Take(LogLineBuffer.BatchSize) is { Count: > 0 } taken)
        {
            if (!await WriteAsync(taken, cancellationToken))
            {
                return;
            }
        }
    }

    private async Task<bool> WriteAsync(IReadOnlyList<LogLine> taken, CancellationToken cancellationToken)
    {
        long dropped = buffer.TakeDropped();
        IReadOnlyList<LogLine> writing = dropped > 0 ? [.. taken, Dropped(dropped)] : taken;

        try
        {
            await LogLineWriting.RunAsync(async () =>
            {
                await using AsyncServiceScope scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<ILogLineRepository>().AddAsync(writing, cancellationToken);
            });
        }
        catch (Exception failure)
        {
            buffer.PutBack(taken, dropped);
            Refused(failure, cancellationToken);

            return false;
        }

        Written(dropped);

        return true;
    }

    private void Refused(Exception failure, CancellationToken cancellationToken)
    {
        if (refused || cancellationToken.IsCancellationRequested)
        {
            return;
        }

        refused = true;
        logger.LogWarning(
            failure,
            "Log lines could not be written to the database; up to {Capacity} are held until it can be written again.",
            LogLineBuffer.Capacity);
    }

    private void Written(long dropped)
    {
        if (dropped > 0)
        {
            logger.LogWarning("{Dropped} " + DroppedLines, dropped);
        }

        if (refused)
        {
            refused = false;
            logger.LogInformation("Log lines are written to the database again.");
        }
    }

    private LogLine Dropped(long dropped)
        => LogLine.Write(
            clock.GetUtcNow().UtcDateTime,
            LogSource.Api,
            LineLevel.Warning,
            typeof(LogLineWriterJob).FullName!,
            $"{dropped} {DroppedLines}",
            null,
            []);
}
