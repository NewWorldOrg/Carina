using Carina.Domain.Encodings;
using Carina.Domain.Events;
using Carina.Domain.Recordings;
using Carina.Infrastructure.Hosting;
using Carina.Infrastructure.Recordings;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

using Puppis.Contracts;

namespace Carina.Infrastructure.Encodings;

public sealed record EncodeLook(EncodeClaimStanding Standing, EncodeJobId? Job, EncodeJobStatus? Ended);

public sealed class EncodeDispatch(
    IServiceScopeFactory scopes,
    EncodeSettings settings,
    EncodeQueueTurn turn,
    RecordingSources sources,
    IAppEventPublisher events,
    TimeProvider clock,
    ILogger<EncodeDispatch> logger) : BackgroundService
{
    private readonly JobRounds rounds = new(logger, clock, "A look at the encode queue");

    public const int MostTriesAtAnEnding = 3;

    private EncodeJob? unwritten;

    private int triesAtTheEnding;

    private EncodeClaimStanding? waitsOn;

    private bool recovered;

    public async Task<EncodeRestartReport> RecoverAsync(CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = scopes.CreateAsyncScope();

        EncodeRestartReport report = await scope.ServiceProvider
            .GetRequiredService<EncodeRestart>()
            .RecoverAsync(cancellationToken);

        if (report.Found > 0)
        {
            events.Signal(AppEventName.EncodeJobs);
        }

        return report;
    }

    public async Task<EncodeLook> LookAsync(CancellationToken cancellationToken)
    {
        EncodeLook look = await LookedAsync(cancellationToken);

        TellTheWait(look.Standing);

        if (look.Standing is EncodeClaimStanding.Claimed || look.Ended is not null)
        {
            events.Signal(AppEventName.EncodeJobs);
        }

        return look;
    }

    private void TellTheWait(EncodeClaimStanding standing)
    {
        EncodeClaimStanding? waits = standing
            is EncodeClaimStanding.AnotherIsRunning
            or EncodeClaimStanding.AViewerHoldsTheCard
            or EncodeClaimStanding.SourcesOutOfReach
            ? standing
            : null;
        EncodeClaimStanding? waited = waitsOn;

        waitsOn = waits;

        if (waits == waited)
        {
            logger.LogDebug("A look at the encode queue came to {Standing}, as the look before it did.", standing);

            return;
        }

        if (waits is EncodeClaimStanding.AnotherIsRunning)
        {
            logger.LogInformation("The ledger holds a running job this process is not running, so the queue waits for it.");

            return;
        }

        if (waits is EncodeClaimStanding.AViewerHoldsTheCard)
        {
            logger.LogInformation("The card is making a picture for someone watching, so the queue waits rather than take it from them.");

            return;
        }

        if (waits is EncodeClaimStanding.SourcesOutOfReach)
        {
            logger.LogInformation(
                "Every job waiting in the encode queue is for a recording on an output root that is not within reach of this process, so the queue waits for one to come back.");

            return;
        }

        logger.LogInformation("The encode queue no longer waits; what held it back ({Waited}) is over.", waited);
    }

    private async Task<EncodeLook> LookedAsync(CancellationToken cancellationToken)
    {
        if (unwritten is not null)
        {
            await WriteTheEndingAsync(cancellationToken);
            events.Signal(AppEventName.EncodeJobs);
        }

        if (await PutBackAbandonedAsync(cancellationToken) > 0)
        {
            events.Signal(AppEventName.EncodeJobs);
        }

        if (await turn.YieldsToAViewerAsync(cancellationToken))
        {
            return new EncodeLook(EncodeClaimStanding.AViewerHoldsTheCard, null, null);
        }

        await using AsyncServiceScope scope = scopes.CreateAsyncScope();
        IEncodeJobRepository jobs = scope.ServiceProvider.GetRequiredService<IEncodeJobRepository>();
        IReadOnlyList<OutputRoot> withinReach = await sources.WithinReachAsync(cancellationToken);
        EncodeClaim claim = await jobs.ClaimNextAsync(clock.GetUtcNow().UtcDateTime, withinReach, cancellationToken);

        if (claim.Job is not { } job)
        {
            return new EncodeLook(claim.Standing, null, null);
        }

        try
        {
            EncodeJobStatus ended = await scope.ServiceProvider.GetRequiredService<EncodeJobRunner>().RunAsync(job, cancellationToken);

            return new EncodeLook(claim.Standing, job.Id, ended);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(
                "Job {Job} was stopped with this process on attempt {Attempt}; the ledger still holds it as running, and the next start puts it back.",
                job.Id.Wire,
                job.Attempt);

            throw;
        }
        catch (EncodeJobMovedMeanwhileException)
        {
            logger.LogInformation(
                "Job {Job} was moved in the ledger by another hand while it ran on attempt {Attempt}; this run is dropped and the ledger's word stands.",
                job.Id.Wire,
                job.Attempt);

            return new EncodeLook(claim.Standing, job.Id, await SweptAsync(job.Id, cancellationToken));
        }
        catch (Exception failure)
        {
            if (job.Status is not EncodeJobStatus.Running)
            {
                unwritten = job;

                return new EncodeLook(claim.Standing, job.Id, await EndedThenThrewAsync(job, failure, cancellationToken));
            }

            return new EncodeLook(claim.Standing, job.Id, await BrokeAsync(scope.ServiceProvider, job, failure, cancellationToken));
        }
    }

    private async Task<int> PutBackAbandonedAsync(CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = scopes.CreateAsyncScope();

        return await scope.ServiceProvider.GetRequiredService<EncodeRestart>().PutBackAbandonedAsync(cancellationToken);
    }

    private async Task<EncodeJobStatus?> EndedThenThrewAsync(EncodeJob job, Exception failure, CancellationToken cancellationToken)
    {
        string? ledger = null;

        try
        {
            EndingKept kept = await WriteTheEndingAsync(cancellationToken);
            ledger = kept.Ledger;

            return kept.Held;
        }
        finally
        {
            logger.LogError(
                failure,
                "Job {Job} threw on attempt {Attempt} after it had ended {Status}; the ledger {Ledger}.",
                job.Id.Wire,
                job.Attempt,
                job.Status,
                ledger ?? (unwritten is null
                    ? "is no longer owed that ending, but sweeping up after the job broke off"
                    : "has not taken that ending yet, and it is offered again at the next look"));
        }
    }

    private async Task<EncodeJobStatus?> BrokeAsync(
        IServiceProvider services,
        EncodeJob job,
        Exception failure,
        CancellationToken cancellationToken)
    {
        int attempt = job.Attempt;
        EncodeRecovery recovery = job.Broke(settings.MostAttempts, failure, clock.GetUtcNow().UtcDateTime);
        bool written = false;

        try
        {
            await services.GetRequiredService<IEncodeJobRepository>().SaveAsync(job, cancellationToken);
            written = true;

            if (recovery is EncodeRecovery.GivenUp)
            {
                await services.GetRequiredService<EncodeScratchCleaner>().ClearAsync(job, cancellationToken);
            }
        }
        finally
        {
            Told(job, attempt, written ? recovery : null, failure);
        }

        return recovery is EncodeRecovery.PutBack ? null : job.Status;
    }

    private void Told(EncodeJob job, int attempt, EncodeRecovery? recovery, Exception failure)
    {
        if (recovery is null)
        {
            logger.LogError(
                failure,
                "Job {Job} threw on attempt {Attempt}, and the ledger could not be told; it still holds the job as running, and the next look at the queue puts it back or gives it up.",
                job.Id.Wire,
                attempt);

            return;
        }

        if (recovery is EncodeRecovery.PutBack)
        {
            logger.LogWarning(
                failure,
                "Job {Job} threw on attempt {Attempt}; the attempt is discarded and it waits for attempt {Next}.",
                job.Id.Wire,
                attempt,
                job.Attempt);

            return;
        }

        logger.LogError(
            failure,
            "Job {Job} threw on attempt {Attempt}; it was the last of its {Attempts} attempts and the job is given up.",
            job.Id.Wire,
            attempt,
            settings.MostAttempts);
    }

    private async Task<EndingKept> WriteTheEndingAsync(CancellationToken cancellationToken)
    {
        EncodeJob job = unwritten ?? throw new InvalidOperationException("There is no ending waiting to be written.");
        bool written;

        try
        {
            await using AsyncServiceScope scope = scopes.CreateAsyncScope();
            written = await scope.ServiceProvider.GetRequiredService<IEncodeJobRepository>().WriteTheEndingAsync(job, cancellationToken);
        }
        catch (Exception failure) when (failure is not OperationCanceledException)
        {
            triesAtTheEnding++;

            if (triesAtTheEnding < MostTriesAtAnEnding)
            {
                throw;
            }

            logger.LogError(
                failure,
                "Job {Job} ended {Status} on attempt {Attempt} and the ledger refused its ending {Tries} times; the ending is dropped and the row is closed as failed.",
                job.Id.Wire,
                job.Status,
                job.Attempt,
                triesAtTheEnding);

            EncodeJobStatus? closed = await CloseWithoutItsEndingAsync(job, cancellationToken);

            unwritten = null;
            triesAtTheEnding = 0;

            return new EndingKept(closed, "refused that ending and the row is closed without it");
        }

        triesAtTheEnding = 0;
        unwritten = null;

        if (!written)
        {
            EncodeJobStatus? held = await SweptAsync(job.Id, cancellationToken);

            return new EndingKept(
                held,
                held is null ? "no longer holds the job, so that ending is dropped" : "holds the job as another hand left it, and that stands");
        }

        logger.LogWarning(
            "Job {Job} ended {Status} on attempt {Attempt} and the ledger had not taken it; it is written now.",
            job.Id.Wire,
            job.Status,
            job.Attempt);

        await using AsyncServiceScope sweeping = scopes.CreateAsyncScope();
        await sweeping.ServiceProvider.GetRequiredService<EncodeScratchCleaner>().ClearAsync(job, cancellationToken);

        return new EndingKept(job.Status, "has that ending written to it");
    }

    private async Task<EncodeJobStatus?> CloseWithoutItsEndingAsync(EncodeJob ended, CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = scopes.CreateAsyncScope();
        IEncodeJobRepository jobs = scope.ServiceProvider.GetRequiredService<IEncodeJobRepository>();
        EncodeJob? held = await jobs.FindAsync(ended.Id, cancellationToken);

        if (held is null)
        {
            return null;
        }

        EncodeScratchCleaner cleaner = scope.ServiceProvider.GetRequiredService<EncodeScratchCleaner>();

        if (held.Status is not EncodeJobStatus.Running || held.Attempt != ended.Attempt)
        {
            if (held.HasEnded)
            {
                await cleaner.ClearAsync(held, cancellationToken);
            }

            return held.Status;
        }

        held.Fail(EncodeFailure.EndingNotKept, EndingNotKept(ended), clock.GetUtcNow().UtcDateTime);
        await jobs.SaveAsync(held, cancellationToken);
        await cleaner.ClearAsync(held, cancellationToken);

        if (ended.Status is EncodeJobStatus.Completed
            && !await scope.ServiceProvider.GetRequiredService<RecordingEncodeDomainService>().AnotherStandsAtTheNameOfAsync(ended, cancellationToken))
        {
            EncodeScratchFate fate = cleaner.RemoveArtefact(ended);

            logger.LogWarning(
                "Job {Job} had placed {Artefact} before the ledger refused its ending, and no completed job names that file, so it is removed ({Fate}).",
                ended.Id.Wire,
                ended.ArtefactName!.Value,
                fate);
        }

        return held.Status;
    }

    private static string EndingNotKept(EncodeJob ended)
        => ended.Failure is { } failure
            ? $"the job ended {ended.Status} ({failure.Failure}) and the ledger refused that ending {MostTriesAtAnEnding} times"
            : $"the job ended {ended.Status} and the ledger refused that ending {MostTriesAtAnEnding} times";

    private async Task<EncodeJobStatus?> SweptAsync(EncodeJobId id, CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = scopes.CreateAsyncScope();
        EncodeJob? found = await scope.ServiceProvider.GetRequiredService<IEncodeJobRepository>().FindAsync(id, cancellationToken);

        if (found is null)
        {
            return null;
        }

        if (found.HasEnded)
        {
            await scope.ServiceProvider.GetRequiredService<EncodeScratchCleaner>().ClearAsync(found, cancellationToken);
        }

        return found.Status;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        TimeSpan waiting = settings.BeforeFirstLook;

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(waiting, clock, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            waiting = settings.BetweenLooks;

            EncodeLook? look = null;

            if (await rounds.RunAsync(async () => look = await RecoveredThenLookAsync(stoppingToken), stoppingToken) is RoundEnd.Stopped)
            {
                break;
            }

            if (look?.Standing is EncodeClaimStanding.Claimed or EncodeClaimStanding.TakenMeanwhile)
            {
                waiting = TimeSpan.Zero;
            }
        }
    }

    private sealed record EndingKept(EncodeJobStatus? Held, string Ledger);

    private async Task<EncodeLook> RecoveredThenLookAsync(CancellationToken stoppingToken)
    {
        if (!recovered)
        {
            Told(await RecoverAsync(stoppingToken));
            recovered = true;
        }

        return await LookAsync(stoppingToken);
    }

    private void Told(EncodeRestartReport report)
    {
        if (report.Found is 0)
        {
            logger.LogInformation("No encode job was left running by the last process.");

            return;
        }

        logger.LogInformation(
            "{Found} encode job(s) were left running by the last process: {PutBack} put back in the queue, {GivenUp} given up; {Stopped} programme(s) still running were stopped, {Spared} under a written id belonged to someone else.",
            report.Found,
            report.PutBack,
            report.GivenUp,
            report.Stopped,
            report.Spared);
    }
}
