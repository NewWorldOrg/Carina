using Microsoft.Extensions.Logging;

namespace Carina.Infrastructure.Hosting;

public enum RoundEnd
{
    Passed = 0,

    Failed = 1,

    Stopped = 2,
}

public sealed class JobRounds
{
    public const int MostKindsRemembered = 8;

    public const string FailedAnew =
        "{Round} failed; the next one tries again, and a failure of the same kind is not written down again "
        + "until one passes.";

    public const string FailedTheSameWay =
        "{Round} failed the same way again, {Failed} in a row now; the next one tries again.";

    public const string StillFailing =
        "{Round} has failed the same way for {Seconds:0} second(s), {Failed} in a row now; the next one tries again.";

    public const string PassedAgain =
        "{Round} passed again after {Failed} failed one(s) over {Seconds:0} second(s).";

    public static readonly TimeSpan ToldAgainAfter = TimeSpan.FromDays(1);

    private readonly Lock turn = new();

    private readonly Dictionary<string, DateTimeOffset> toldAt = new(StringComparer.Ordinal);

    private readonly ILogger logger;

    private readonly TimeProvider clock;

    private readonly string round;

    private readonly string anew;

    private readonly string still;

    private readonly int holes;

    private int failed;

    private DateTimeOffset failingSince;

    public JobRounds(ILogger logger, TimeProvider clock, string round, string? meanwhile = null)
    {
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(round);

        this.logger = logger;
        this.clock = clock;
        this.round = round;
        anew = meanwhile is null
            ? FailedAnew
            : "{Round} failed, so " + meanwhile + "; the next one tries again, and a failure of the same kind is not "
                + "written down again until one passes.";
        still = meanwhile is null
            ? StillFailing
            : "{Round} has failed the same way for {Seconds:0} second(s), {Failed} in a row now, so " + meanwhile
                + "; the next one tries again.";
        holes = meanwhile is null ? 0 : LineHoles.In(meanwhile);
    }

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

    public void Failed(Exception failure, params object?[] about)
    {
        ArgumentNullException.ThrowIfNull(failure);
        ArgumentNullException.ThrowIfNull(about);

        if (about.Length != holes)
        {
            throw new ArgumentException(
                $"The line has {holes} hole(s) of its own and {about.Length} value(s) were handed in: {anew}",
                nameof(about));
        }

        string kind = FailureKind.Of(failure);
        Telling telling;
        int inARow;
        TimeSpan over;

        lock (turn)
        {
            DateTimeOffset now = clock.GetUtcNow();

            if (failed is 0)
            {
                failingSince = now;
            }

            failed++;
            inARow = failed;
            over = now - failingSince;
            telling = Tell(kind, now);
        }

        if (telling is Telling.Anew)
        {
            logger.LogError(failure, anew, [round, .. about]);

            return;
        }

        if (telling is Telling.Again)
        {
            logger.LogError(failure, still, [round, over.TotalSeconds, inARow, .. about]);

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
            toldAt.Clear();
        }

        logger.LogInformation(PassedAgain, round, after, over.TotalSeconds);
    }

    private Telling Tell(string kind, DateTimeOffset now)
    {
        if (toldAt.TryGetValue(kind, out DateTimeOffset told))
        {
            if (now - told < ToldAgainAfter)
            {
                return Telling.Quiet;
            }

            toldAt[kind] = now;

            return Telling.Again;
        }

        if (toldAt.Count >= MostKindsRemembered)
        {
            toldAt.Clear();
        }

        toldAt[kind] = now;

        return Telling.Anew;
    }

    private enum Telling
    {
        Quiet = 0,

        Anew = 1,

        Again = 2,
    }
}
