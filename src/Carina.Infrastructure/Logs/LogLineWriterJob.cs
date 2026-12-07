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

    private readonly SemaphoreSlim oneRound = new(1, 1);

    private bool refused;

    private bool heldBack;

    private long letGo;

    private long saidLetGo;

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

        await Task.WhenAny(elapsed, heldBack ? elapsed : buffer.Filled);
        await waiting.CancelAsync();

        return !stoppingToken.IsCancellationRequested;
    }

    public bool WriteHeldWithin(TimeSpan atMost)
    {
        Task<bool> writing = Task.Run(() => WriteHeldWithinAsync(atMost), CancellationToken.None);

        try
        {
            return writing.Wait(atMost) && writing.Result;
        }
        catch (AggregateException)
        {
            return false;
        }
    }

    public override void Dispose()
    {
        oneRound.Dispose();
        base.Dispose();
    }

    private async Task<bool> WriteHeldWithinAsync(TimeSpan atMost)
    {
        using CancellationTokenSource over = new(atMost);

        if (!await oneRound.WaitAsync(atMost, CancellationToken.None))
        {
            return false;
        }

        try
        {
            await WriteRoundAsync(over.Token);

            return !heldBack;
        }
        finally
        {
            oneRound.Release();
        }
    }

    private async Task WriteHeldAsync(CancellationToken cancellationToken)
    {
        await oneRound.WaitAsync(CancellationToken.None);

        try
        {
            await WriteRoundAsync(cancellationToken);
        }
        finally
        {
            oneRound.Release();
        }
    }

    private async Task WriteRoundAsync(CancellationToken cancellationToken)
    {
        heldBack = false;

        while (!heldBack && Taken() is { } taken)
        {
            heldBack = !await WriteAsync(taken, cancellationToken);
        }
    }

    private IReadOnlyList<LogLine>? Taken()
    {
        IReadOnlyList<LogLine> taken = buffer.Take(LogLineBuffer.BatchSize);

        return taken.Count > 0 || letGo > 0 ? taken : null;
    }

    private async Task<bool> WriteAsync(IReadOnlyList<LogLine> taken, CancellationToken cancellationToken)
    {
        long dropped = buffer.TakeDropped();
        long counted = letGo;

        try
        {
            await AddAsync([.. taken, .. Counts(dropped, counted)], cancellationToken);
        }
        catch (Exception refusal) when (RefusesWhatALineHolds(refusal))
        {
            buffer.PutBack([], dropped);

            return await WriteLineByLineAsync(taken, refusal, cancellationToken);
        }
        catch (Exception failure)
        {
            buffer.PutBack(taken, dropped);
            Refused(failure, cancellationToken);

            return false;
        }

        Written(dropped, counted);

        return true;
    }

    private async Task<bool> WriteLineByLineAsync(
        IReadOnlyList<LogLine> taken,
        Exception batchRefusal,
        CancellationToken cancellationToken)
    {
        long refusedHere = 0;
        Exception lastRefusal = batchRefusal;

        for (int at = 0; at < taken.Count; at++)
        {
            try
            {
                await AddAsync([taken[at]], cancellationToken);
            }
            catch (Exception refusal) when (RefusesWhatALineHolds(refusal))
            {
                refusedHere++;
                lastRefusal = refusal;
            }
            catch (Exception failure)
            {
                buffer.PutBack([.. taken.Skip(at)], 0);
                LetGo(refusedHere, lastRefusal);
                Refused(failure, cancellationToken);

                return false;
            }
        }

        LetGo(refusedHere, lastRefusal);

        if (refusedHere == taken.Count)
        {
            return false;
        }

        Written(0, 0);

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

    private void LetGo(long refusedHere, Exception lastRefusal)
    {
        if (refusedHere is 0)
        {
            return;
        }

        letGo += refusedHere;

        if (saidLetGo is 0)
        {
            saidLetGo = refusedHere;
            logger.LogWarning(lastRefusal, "{Dropped} " + RefusedLines, refusedHere);
        }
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

    private void Written(long dropped, long counted)
    {
        if (dropped > 0)
        {
            logger.LogWarning("{Dropped} " + DroppedLines, dropped);
        }

        if (counted > saidLetGo)
        {
            logger.LogWarning("{Dropped} " + RefusedLines, counted);
        }

        if (counted > 0)
        {
            letGo -= counted;
            saidLetGo = 0;
        }

        if (refused)
        {
            refused = false;
            logger.LogInformation("Log lines are written to the database again.");
        }
    }

    private IEnumerable<LogLine> Counts(long dropped, long counted)
    {
        if (dropped > 0)
        {
            yield return Said($"{dropped} {DroppedLines}");
        }

        if (counted > 0)
        {
            yield return Said($"{counted} {RefusedLines}");
        }
    }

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
