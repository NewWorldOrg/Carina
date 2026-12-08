using Microsoft.Extensions.Logging;

namespace Carina.Infrastructure.Hosting;

public enum RoundEnd
{
    Passed = 0,

    Failed = 1,

    Stopped = 2,
}

public sealed class JobRounds(ILogger logger, TimeProvider clock, string round, string? meanwhile = null)
{
    public const int MostKindsRemembered = 8;

    public const string FailedAnew =
        "{Round} failed; the next one tries again, and a failure of the same kind is not written down again "
        + "until one passes.";

    public const string FailedAnewMeanwhile =
        "{Round} failed, so {Meanwhile}; the next one tries again, and a failure of the same kind is not written "
        + "down again until one passes.";

    public const string FailedTheSameWay =
        "{Round} failed the same way again, {Failed} in a row now; the next one tries again.";

    public const string PassedAgain =
        "{Round} passed again after {Failed} failed one(s) over {Seconds:0} second(s).";

    private readonly Lock turn = new();

    private readonly HashSet<string> told = new(StringComparer.Ordinal);

    private int failed;

    private DateTimeOffset failingSince;

    public async Task<RoundEnd> RunAsync(Func<Task> work, CancellationToken stopsTheJob)
    {
        ArgumentNullException.ThrowIfNull(work);

        try
        {
            await work();
        }
        catch (OperationCanceledException) when (stopsTheJob.IsCancellationRequested)
        {
            return RoundEnd.Stopped;
        }
        catch (Exception failure)
        {
            Failed(failure);

            return RoundEnd.Failed;
        }

        Passed();

        return RoundEnd.Passed;
    }

    public void Failed(Exception failure)
    {
        ArgumentNullException.ThrowIfNull(failure);

        string kind = FailureKind.Of(failure);
        bool news;
        int inARow;

        lock (turn)
        {
            if (failed is 0)
            {
                failingSince = clock.GetUtcNow();
            }

            failed++;
            inARow = failed;

            if (told.Count >= MostKindsRemembered && !told.Contains(kind))
            {
                told.Clear();
            }

            news = told.Add(kind);
        }

        if (news && meanwhile is { } alongside)
        {
            logger.LogError(failure, FailedAnewMeanwhile, round, alongside);

            return;
        }

        if (news)
        {
            logger.LogError(failure, FailedAnew, round);

            return;
        }

        logger.LogDebug(failure, FailedTheSameWay, round, inARow);
    }

    public void Passed()
    {
        int after;
        TimeSpan over;

        lock (turn)
        {
            if (failed is 0)
            {
                return;
            }

            after = failed;
            over = clock.GetUtcNow() - failingSince;
            failed = 0;
            told.Clear();
        }

        logger.LogInformation(PassedAgain, round, after, over.TotalSeconds);
    }
}
