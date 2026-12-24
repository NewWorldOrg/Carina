using System.Globalization;

using Carina.Domain.Segments;
using Carina.Infrastructure.Hosting;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Carina.Infrastructure.Segments;

public sealed record SegmentTrainingLook(SpareTimeVerdict? Verdict, SegmentLearningRound? Round);

public sealed class SegmentTrainingJob(
    IServiceScopeFactory scopes,
    SegmentTrainingSettings settings,
    TimeProvider clock,
    ILogger<SegmentTrainingJob> logger) : BackgroundService
{
    private readonly JobRounds looks = new(logger, clock, "The day's round of learning");

    public async Task<SegmentTrainingLook> LookAsync(CancellationToken cancellationToken)
    {
        await using AsyncServiceScope holding = scopes.CreateAsyncScope();
        DateTime now = Now();
        DateOnly day = SegmentLearningRound.DayOf(now);

        if (!await holding.ServiceProvider.GetRequiredService<SegmentLearningRoundDomainService>().IsDueAsync(day, cancellationToken))
        {
            return new SegmentTrainingLook(null, null);
        }

        SpareTimeVerdict verdict = await SpareAsync(holding.ServiceProvider, cancellationToken);

        if (verdict is not SpareTimeVerdict.Spare)
        {
            return new SegmentTrainingLook(verdict, null);
        }

        await using IAsyncDisposable? turn = await holding.ServiceProvider.GetRequiredService<ISegmentLearningRoundRepository>().HoldAsync(cancellationToken);
        await using AsyncServiceScope scope = scopes.CreateAsyncScope();
        SegmentLearningRoundDomainService rounds = scope.ServiceProvider.GetRequiredService<SegmentLearningRoundDomainService>();

        if (turn is null || !await rounds.IsDueAsync(day, cancellationToken))
        {
            return new SegmentTrainingLook(null, null);
        }

        LearningResult result = await LearnedAsync(scope.ServiceProvider, rounds, day, now, cancellationToken);

        if (!SegmentLearningRound.IsKept(result.Outcome))
        {
            logger.LogInformation(
                "The round of learning of {Day:O} stopped partway, because the machine was needed, and threw what it learned away; it is taken again in spare time.",
                day);

            return new SegmentTrainingLook(verdict, null);
        }

        SegmentLearningRound round = await rounds.EndAsync(day, now, result, cancellationToken);
        Told(round);

        return new SegmentTrainingLook(verdict, round);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        TimeSpan waiting = settings.BeforeFirstLook;

        while (await WaitAsync(waiting, stoppingToken))
        {
            waiting = settings.BetweenLooks;

            await OnceAsync(stoppingToken);
        }
    }

    private async Task<SpareTimeVerdict> SpareAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        DateTime now = Now();

        return SpareTime.Judge(await services.GetRequiredService<IOccupancyReader>().ReadAsync(now, cancellationToken), now);
    }

    private async Task<LearningResult> LearnedAsync(
        IServiceProvider services,
        SegmentLearningRoundDomainService rounds,
        DateOnly day,
        DateTime started,
        CancellationToken cancellationToken)
    {
        try
        {
            if (!await rounds.HasNewsAsync(cancellationToken))
            {
                return LearningResult.NothingNew;
            }

            SegmentModelVersion inUse = await services.GetRequiredService<ISegmentModelVersionRepository>().InUseAsync(cancellationToken);

            return await services.GetRequiredService<ISegmentTrainer>().TrainAsync(
                inUse.Model,
                async token => await SpareAsync(services, token) is SpareTimeVerdict.Spare,
                cancellationToken);
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            await KeepFailedAsync(rounds, day, started);

            throw;
        }
    }

    private async Task KeepFailedAsync(SegmentLearningRoundDomainService rounds, DateOnly day, DateTime started)
    {
        try
        {
            await rounds.EndAsync(day, started, LearningResult.Failed, CancellationToken.None);
        }
        catch (Exception failure)
        {
            logger.LogError(failure, "The failed round of learning of {Day:O} could not be kept as finished; it is taken again at the next look.", day);
        }
    }

    private async Task OnceAsync(CancellationToken stoppingToken)
    {
        await looks.RunAsync(() => LookAsync(stoppingToken), stoppingToken);
    }

    private DateTime Now() => clock.GetUtcNow().UtcDateTime;

    private async Task<bool> WaitAsync(TimeSpan waiting, CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(waiting, clock, stoppingToken);

            return true;
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            return false;
        }
    }

    private static string Told(ThemeFigures? figures, string themes)
        => figures is null
            ? $"no {themes} to try"
            : string.Create(CultureInfo.InvariantCulture, $"{figures.Right} {themes} right in {figures.Series} series ({figures.RightShare:P1})");

    private void Told(SegmentLearningRound round)
    {
        if (round.Figures is not { } figures)
        {
            logger.LogInformation("The round of learning of {Day:O} ended {Outcome}.", round.Day, round.Outcome);

            return;
        }

        logger.LogInformation(
            "The round of learning of {Day:O} ended {Outcome}: {Openings}, {Endings}.",
            round.Day,
            round.Outcome,
            Told(figures.Opening, "openings"),
            Told(figures.Ending, "endings"));

        if (round.Version is int made)
        {
            logger.LogInformation("Version {Version} of the model is in use from now on, and the recordings are detected again with it in spare time.", made);
        }
    }
}
