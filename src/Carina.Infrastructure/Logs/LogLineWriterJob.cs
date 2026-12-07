using Carina.Domain.Logs;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

using Npgsql;

using LineLevel = Carina.Domain.Logs.LogLevel;

namespace Carina.Infrastructure.Logs;

public sealed class LogLineWriterJob(
    IServiceScopeFactory scopes,
    LogLineBuffer buffer,
    TimeProvider clock,
    ILogger<LogLineWriterJob> logger) : BackgroundService
{
    public const string DroppedLines = "log line(s) were dropped while the database could not be written.";

    public const string RefusedLines = "log line(s) were refused by the database and let go.";

    private const string DataException = "22";

    private const string IntegrityConstraintViolation = "23";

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
            await AddAsync(writing, cancellationToken);
        }
        catch (Exception refusal) when (RefusesWhatALineHolds(refusal))
        {
            buffer.PutBack([], dropped);

            return await WriteLineByLineAsync(taken, cancellationToken);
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

    private async Task<bool> WriteLineByLineAsync(IReadOnlyList<LogLine> taken, CancellationToken cancellationToken)
    {
        long letGo = 0;
        Exception? lastRefusal = null;

        for (int at = 0; at < taken.Count; at++)
        {
            try
            {
                await AddAsync([taken[at]], cancellationToken);
            }
            catch (Exception refusal) when (RefusesWhatALineHolds(refusal))
            {
                letGo++;
                lastRefusal = refusal;
            }
            catch (Exception failure)
            {
                buffer.PutBack([.. taken.Skip(at)], 0);
                LetGo(letGo, lastRefusal);
                Refused(failure, cancellationToken);

                return false;
            }
        }

        LetGo(letGo, lastRefusal);
        Written(0);

        return true;
    }

    private Task AddAsync(IReadOnlyList<LogLine> writing, CancellationToken cancellationToken)
        => LogLineWriting.RunAsync(async () =>
        {
            await using AsyncServiceScope scope = scopes.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<ILogLineRepository>().AddAsync(writing, cancellationToken);
        });

    private static bool RefusesWhatALineHolds(Exception failure)
    {
        for (Exception? walking = failure; walking is not null; walking = walking.InnerException)
        {
            if (walking is PostgresException { SqlState: { } state } && IsAboutTheRow(state))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsAboutTheRow(string sqlState)
        => sqlState.StartsWith(DataException, StringComparison.Ordinal)
           || sqlState.StartsWith(IntegrityConstraintViolation, StringComparison.Ordinal);

    private void LetGo(long letGo, Exception? lastRefusal)
    {
        if (letGo is 0)
        {
            return;
        }

        logger.LogWarning(lastRefusal, "{Dropped} " + RefusedLines, letGo);
        buffer.Hold(Said($"{letGo} {RefusedLines}"));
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

    private LogLine Dropped(long dropped) => Said($"{dropped} {DroppedLines}");

    private LogLine Said(string message)
        => LogLine.Write(
            clock.GetUtcNow().UtcDateTime,
            LogSource.Api,
            LineLevel.Warning,
            typeof(LogLineWriterJob).FullName!,
            message,
            null,
            []);
}
