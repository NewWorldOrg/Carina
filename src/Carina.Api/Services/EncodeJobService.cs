using Carina.Api.Common;
using Carina.Domain.Base;
using Carina.Domain.Encodings;
using Carina.Domain.Events;
using Carina.Domain.Machines;
using Carina.Domain.Recordings;
using Carina.Infrastructure.Encodings;

using Puppis.Contracts;

namespace Carina.Api.Services;

public sealed record EncodeJobDraft(RecordingId RecordingId, bool MakeItAgain);

public sealed record EncodeJobView(EncodeJob Job, TimeSpan? QuietFor, bool Stalled, bool WaitingForAViewer, EncodeCodec? Codec);

public sealed class EncodeJobService(
    IEncodeJobRepository jobs,
    IEncodeProfileRepository profiles,
    EncodeQueueDomainService queue,
    EncodeSetDomainService sets,
    EncodeSetGroundReader ground,
    IStrayProgrammes strays,
    EncodeScratchCleaner cleaner,
    EncodeSettings settings,
    EncodeQueueTurn turn,
    IAppEventPublisher events,
    TimeProvider clock,
    ILogger<EncodeJobService> logger)
{
    public async Task<ServiceResult<PaginatedList<EncodeJobView>>> ListAsync(EncodeJobQuery query, CancellationToken cancellationToken)
    {
        PaginatedList<EncodeJob> found = await jobs.ListAsync(query, cancellationToken);
        DateTime now = Now();
        bool yielding = await turn.YieldsToAViewerAsync(cancellationToken);
        Dictionary<EncodeProfileId, EncodeCodec> made = (await profiles.ListAsync(cancellationToken))
            .ToDictionary(profile => profile.Id, profile => profile.Codec);

        return ServiceResult<PaginatedList<EncodeJobView>>.Success(new PaginatedList<EncodeJobView>(
            [.. found.Items.Select(job => Seen(job, now, yielding, made.TryGetValue(job.ProfileId, out EncodeCodec codec) ? codec : null))],
            found.Total,
            found.CurrentPage,
            found.PerPage));
    }

    public async Task<ServiceResult<EncodeSpells>> RecentSpellsAsync(CancellationToken cancellationToken)
        => ServiceResult<EncodeSpells>.Success(EncodeSpells.Of(
            await jobs.RecentSpellsAsync(EncodeSpells.MostLookedAt, cancellationToken)));

    public Task<ServiceResult<EncodeJobView, EncodingFailure>> QueueAsync(EncodeJobDraft draft, CancellationToken cancellationToken)
        => QueueAsync(draft, null, cancellationToken);

    private async Task<ServiceResult<EncodeJobView, EncodingFailure>> QueueAsync(
        EncodeJobDraft draft,
        EncodeJobId? again,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(draft);

        EncodeJobAsked asked = new(draft.RecordingId, draft.MakeItAgain);
        EncodeQueueing admitted = await queue.AdmitAsync(asked, cancellationToken);

        if (admitted.Refusal is not null)
        {
            return Refused(draft, admitted);
        }

        EncodeSetAgreement? agreed = await sets.AgreeAsync(await ground.ReadAsync(cancellationToken), Now(), cancellationToken);

        if (agreed is null)
        {
            return Failure(
                "The encode settings name no output root this process holds for writing, so there is nowhere to put an artefact and nothing is queued.",
                EncodingFailure.NowhereToPutAnArtefact);
        }

        Told(agreed);

        EncodeJob queued = EncodeQueueDomainService.Queue(asked, admitted, agreed.Rows, Now());

        await jobs.AddAsync(queued, cancellationToken);

        events.Signal(AppEventName.EncodeJobs);
        Told(queued, again);

        return ServiceResult<EncodeJobView, EncodingFailure>.Success(
            Seen(queued, Now(), await turn.YieldsToAViewerAsync(cancellationToken), agreed.Rows.Profile.Codec));
    }

    public async Task<ServiceResult<IReadOnlyList<EncodeRerunRow>>> RerunAsync(IReadOnlyList<EncodeJobId> ids, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ids);

        List<EncodeRerunRow> rows = new(ids.Count);

        foreach (EncodeJobId id in ids)
        {
            rows.Add(await RerunAsync(id, cancellationToken));
        }

        return ServiceResult<IReadOnlyList<EncodeRerunRow>>.Success(rows);
    }

    private async Task<EncodeRerunRow> RerunAsync(EncodeJobId id, CancellationToken cancellationToken)
    {
        if (await jobs.FindAsync(id, cancellationToken) is not { } job)
        {
            return EncodeRerunRow.NoSuchJob(id);
        }

        if (!EncodeReruns.CanRunAgain(job))
        {
            return EncodeRerunRow.NotFailed(id, job);
        }

        ServiceResult<EncodeJobView, EncodingFailure> queued = await QueueAsync(
            new EncodeJobDraft(job.RecordingId, job.MakesItAgain),
            id,
            cancellationToken);

        return queued.IsSuccess
            ? EncodeRerunRow.QueuedAgain(id, queued.Data!)
            : EncodeRerunRow.NotQueued(id, queued.ErrorMessage!, queued.ErrorType);
    }

    public async Task<ServiceResult<EncodeJobView, EncodingFailure>> CancelAsync(EncodeJobId id, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(id);

        if (await jobs.FindAsync(id, cancellationToken) is not { } job)
        {
            return Failure($"The ledger holds no job {id.Wire}.", EncodingFailure.NoSuchJob);
        }

        RunningProgramme? running = job.Programme;
        EncodeJobStatus stood = job.Status;

        if (job.CallOff(Now()) is EncodeCallOff.AlreadyOver)
        {
            return Failure($"Job {id.Wire} already ended as {job.Status}, and cannot be called off.", EncodingFailure.AlreadyOver);
        }

        try
        {
            await jobs.SaveAsync(job, cancellationToken);
        }
        catch (EncodeJobMovedMeanwhileException)
        {
            return Failure($"Job {id.Wire} moved in the ledger while it was being called off; read it again.", EncodingFailure.MovedMeanwhile);
        }

        events.Signal(AppEventName.EncodeJobs);

        StrayStop? stop = running is null ? null : strays.Stop(running);

        try
        {
            await cleaner.ClearAsync(job, cancellationToken);
        }
        finally
        {
            Told(job, stood, running, stop);
        }

        return ServiceResult<EncodeJobView, EncodingFailure>.Success(
            Seen(
                job,
                Now(),
                await turn.YieldsToAViewerAsync(cancellationToken),
                (await profiles.FindAsync(job.ProfileId, cancellationToken))?.Codec));
    }

    private void Told(EncodeSetAgreement agreed)
    {
        if (!agreed.Writes)
        {
            return;
        }

        logger.LogInformation(
            "What the settings say was written down as profile {Profile} and destination {Destination} before queueing; {Retired} row(s) that said otherwise were retired.",
            agreed.Rows.Profile.Id.Wire,
            agreed.Rows.Destination.Id.Wire,
            agreed.ProfilesRetired.Count + agreed.DestinationsRetired.Count);
    }

    private void Told(EncodeJob queued, EncodeJobId? again)
    {
        if (again is null)
        {
            logger.LogInformation("Job {Job} was queued for recording {Recording} by request.", queued.Id.Wire, queued.RecordingId.Wire);

            return;
        }

        logger.LogInformation(
            "Job {Job} was queued for recording {Recording} by request, to run failed job {Earlier} again.",
            queued.Id.Wire,
            queued.RecordingId.Wire,
            again.Wire);
    }

    private void Told(EncodeJob job, EncodeJobStatus stood, RunningProgramme? running, StrayStop? stop)
    {
        if (running is null || stop is null)
        {
            logger.LogInformation("Job {Job} was called off while {Status}.", job.Id.Wire, stood);

            return;
        }

        if (stop.Fate is not StrayFate.CouldNotBeStopped)
        {
            logger.LogInformation(
                "Job {Job} was called off while running as process {Process}: {Fate}.",
                job.Id.Wire,
                running.ProcessId,
                stop.Fate);

            return;
        }

        logger.LogError(
            stop.Cause,
            "Job {Job} was called off while running as process {Process}, but the process could not be stopped and is still running: {Reason}",
            job.Id.Wire,
            running.ProcessId,
            stop.Why);
    }

    private EncodeJobView Seen(EncodeJob job, DateTime now, bool yielding, EncodeCodec? codec)
        => new(
            job,
            job.QuietFor(now),
            job.IsStalled(now, settings.StalledAfter),
            yielding && job.Status is EncodeJobStatus.Queued,
            codec);

    private DateTime Now() => clock.GetUtcNow().UtcDateTime;

    private static ServiceResult<EncodeJobView, EncodingFailure> Refused(EncodeJobDraft draft, EncodeQueueing queueing)
        => queueing.Refusal switch
        {
            EncodeQueueRefusal.NoSuchRecording => Failure(
                $"The ledger holds no recording {draft.RecordingId.Wire}.",
                EncodingFailure.NoSuchRecording),
            EncodeQueueRefusal.RecordingStillBeingWritten => Failure(
                $"Recording {draft.RecordingId.Wire} is still being written, and is encoded once it has ended.",
                EncodingFailure.RecordingStillBeingWritten),
            EncodeQueueRefusal.RecordingFailed => Failure(
                $"Recording {draft.RecordingId.Wire} failed, so there is nothing to encode.",
                EncodingFailure.RecordingFailed),
            EncodeQueueRefusal.AlreadyInTheQueue => Failure(
                $"Recording {draft.RecordingId.Wire} already has job {queueing.Earlier!.Id.Wire} {Standing(queueing.Earlier)}; it is not queued twice.",
                EncodingFailure.AlreadyInTheQueue),
            EncodeQueueRefusal.AlreadyEncoded => Failure(
                $"Recording {draft.RecordingId.Wire} was already encoded with profile {queueing.Earlier!.ProfileId.Wire} by job {queueing.Earlier.Id.Wire}, and a recording has one artefact at most unless it is asked for again.",
                EncodingFailure.AlreadyEncoded),
            _ => throw new InvalidOperationException($"A job is refused for one of the reasons named, and this one came to {queueing.Refusal}."),
        };

    private static string Standing(EncodeJob job)
        => job.Status is EncodeJobStatus.Running ? "running" : "waiting";

    private static ServiceResult<EncodeJobView, EncodingFailure> Failure(string message, EncodingFailure failure)
        => ServiceResult<EncodeJobView, EncodingFailure>.Failure(message, failure);
}
