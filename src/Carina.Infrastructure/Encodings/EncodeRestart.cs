using Carina.Domain.Encodings;
using Carina.Domain.Machines;
using Carina.Domain.Recordings;

using Microsoft.Extensions.Logging;

namespace Carina.Infrastructure.Encodings;

public sealed record EncodeRestartReport(int PutBack, int GivenUp, int Stopped, int Spared)
{
    public int Found => PutBack + GivenUp;
}

public sealed class EncodeRestart(
    IEncodeJobRepository jobs,
    IStrayProgrammes strays,
    EncodeScratchCleaner cleaner,
    EncodeArtefactSuccession succession,
    EncodeSettings settings,
    TimeProvider clock,
    ILogger<EncodeRestart> logger)
{
    public async Task<EncodeRestartReport> RecoverAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<EncodeJob> found = await jobs.ListRunningAsync(cancellationToken);
        int putBack = 0;
        int givenUp = 0;
        int stopped = 0;
        int spared = 0;

        foreach (EncodeJob job in found)
        {
            StrayFate? fate = StopWhatItLeftRunning(job);
            stopped += fate is StrayFate.Stopped ? 1 : 0;
            spared += fate is StrayFate.AnotherProgrammeHasThatId ? 1 : 0;

            int attemptItWasOn = job.Attempt;
            EncodeRecovery recovery = job.Recover(settings.MostAttempts, clock.GetUtcNow().UtcDateTime);

            await SettleAsync(job, recovery, cancellationToken);

            if (recovery is EncodeRecovery.PutBack)
            {
                putBack++;
                logger.LogWarning(
                    "Job {Job} was running when this process last stopped; attempt {Attempt} is discarded and it waits for attempt {Next}. Its work file is left where it is.",
                    job.Id.Wire,
                    attemptItWasOn,
                    job.Attempt);
            }
            else
            {
                givenUp++;
                logger.LogWarning(
                    "Job {Job} was running when this process last stopped, on the last of its {Attempts} attempts, and is given up as {Failure}.",
                    job.Id.Wire,
                    settings.MostAttempts,
                    job.Failure!.Failure);
            }
        }

        await SettleTheMadeAgainAsync(cancellationToken);

        return new EncodeRestartReport(putBack, givenUp, stopped, spared);
    }

    public async Task<int> PutBackAbandonedAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<EncodeJob> found = await jobs.ListRunningAsync(cancellationToken);

        foreach (EncodeJob job in found)
        {
            StopWhatItLeftRunning(job);

            int attemptItWasOn = job.Attempt;
            EncodeRecovery recovery = job.Abandoned(settings.MostAttempts, clock.GetUtcNow().UtcDateTime);

            await SettleAsync(job, recovery, cancellationToken);
            ToldAbandoned(job, attemptItWasOn, recovery);
        }

        return found.Count;
    }

    private StrayFate? StopWhatItLeftRunning(EncodeJob job)
    {
        if (job.Programme is not { } left)
        {
            return null;
        }

        StrayStop stop = strays.Stop(left);
        Told(job, left, stop);

        return stop.Fate;
    }

    private async Task SettleAsync(EncodeJob job, EncodeRecovery recovery, CancellationToken cancellationToken)
    {
        await jobs.SaveAsync(job, cancellationToken);

        if (recovery is EncodeRecovery.GivenUp)
        {
            await cleaner.ClearAsync(job, cancellationToken);
        }
    }

    private void ToldAbandoned(EncodeJob job, int attemptItWasOn, EncodeRecovery recovery)
    {
        if (recovery is EncodeRecovery.PutBack)
        {
            logger.LogWarning(
                "Job {Job} stood as running in the ledger on attempt {Attempt} while this process ran no job, as a run that broke off "
                + "without the ledger being told leaves it; the attempt is discarded and it waits for attempt {Next}. Its work file is left "
                + "where it is.",
                job.Id.Wire,
                attemptItWasOn,
                job.Attempt);

            return;
        }

        logger.LogWarning(
            "Job {Job} stood as running in the ledger on attempt {Attempt} while this process ran no job, as a run that broke off "
            + "without the ledger being told leaves it; it was the last of its {Attempts} attempts and it is given up as {Failure}.",
            job.Id.Wire,
            attemptItWasOn,
            settings.MostAttempts,
            job.Failure!.Failure);
    }

    private async Task SettleTheMadeAgainAsync(CancellationToken cancellationToken)
    {
        foreach (RecordingId recording in await jobs.ListRecordingsMadeMoreThanOnceAsync(cancellationToken))
        {
            try
            {
                await succession.SettleAsync(recording, cancellationToken);
            }
            catch (Exception failure) when (failure is not OperationCanceledException)
            {
                logger.LogError(
                    failure,
                    "What earlier jobs of recording {Recording} made could not be settled; it is tried again at the next start.",
                    recording.Wire);
            }
        }
    }

    private void Told(EncodeJob job, RunningProgramme left, StrayStop stop)
    {
        switch (stop.Fate)
        {
            case StrayFate.Stopped:
                logger.LogWarning(
                    "Job {Job} left process {Process} (begun {Began:O}) running when the last process died; it has been stopped.",
                    job.Id.Wire,
                    left.ProcessId,
                    left.StartedAt);
                break;
            case StrayFate.AnotherProgrammeHasThatId:
                logger.LogInformation(
                    "Job {Job} wrote down process {Process} (begun {Began:O}); what runs under that id now began at another time and is left alone.",
                    job.Id.Wire,
                    left.ProcessId,
                    left.StartedAt);
                break;
            case StrayFate.CouldNotBeStopped:
                logger.LogError(
                    stop.Cause,
                    "Job {Job} left process {Process} (begun {Began:O}) running, and it could not be stopped: {Reason}",
                    job.Id.Wire,
                    left.ProcessId,
                    left.StartedAt,
                    stop.Why);
                break;
            default:
                logger.LogInformation(
                    "Job {Job} wrote down process {Process} (begun {Began:O}), which is already gone.",
                    job.Id.Wire,
                    left.ProcessId,
                    left.StartedAt);
                break;
        }
    }
}
