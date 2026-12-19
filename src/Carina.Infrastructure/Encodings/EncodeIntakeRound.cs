using Carina.Domain.Encodings;
using Carina.Domain.Events;
using Carina.Domain.Recordings;
using Carina.Infrastructure.Logs;

using Microsoft.Extensions.Logging;

using Puppis.Contracts;

namespace Carina.Infrastructure.Encodings;

public sealed record EncodeIntake(
    int Waiting,
    int Queued,
    EncodeUnaskedStanding Standing,
    bool Automatically);

public sealed class EncodeIntakeRound(
    IEncodeIntakeReader intake,
    IEncodeJobRepository jobs,
    EncodeSetDomainService sets,
    EncodeSetGroundReader ground,
    IEncodeAutoRunReader autoRun,
    IAppEventPublisher events,
    TroublesAlreadyTold told,
    TimeProvider clock,
    ILogger<EncodeIntakeRound> logger)
{
    public const int PerLook = 100;

    private const string Unsettled = "encode-intake-unsettled";

    public async Task<EncodeIntake> TakeAsync(CancellationToken cancellationToken)
    {
        if (!(await autoRun.ReadAsync(cancellationToken)).Automatically)
        {
            NoLongerUnsettled();

            return new EncodeIntake(0, 0, EncodeUnaskedStanding.Settled, Automatically: false);
        }

        IReadOnlyList<RecordingId> waiting = await intake.NeverQueuedAsync(PerLook, cancellationToken);

        if (waiting.Count is 0)
        {
            NoLongerUnsettled();

            return new EncodeIntake(0, 0, EncodeUnaskedStanding.Settled, Automatically: true);
        }

        EncodeSetAgreement? agreed = await sets.AgreeAsync(
            await ground.ReadAsync(cancellationToken),
            clock.GetUtcNow().UtcDateTime,
            cancellationToken);

        if (agreed is not { Rows: { Destination: { } destination, Profile: { } profile } })
        {
            logger.Log(
                told.IsNews(Unsettled, Guid.Empty, $"{waiting.Count}:{EncodeUnaskedStanding.NothingIsDefined}") ? LogLevel.Warning : LogLevel.Debug,
                "{Waiting} recording(s) that have ended have never been offered to the encode queue, and this machine "
                + "cannot settle where an artefact goes without being asked: {Standing}.",
                waiting.Count,
                EncodeUnaskedStanding.NothingIsDefined);

            return new EncodeIntake(waiting.Count, 0, EncodeUnaskedStanding.NothingIsDefined, Automatically: true);
        }

        Told(agreed);
        NoLongerUnsettled();

        foreach (RecordingId recording in waiting)
        {
            cancellationToken.ThrowIfCancellationRequested();

            EncodeJob job = EncodeJob.Queue(
                EncodeJobId.New(),
                recording,
                profile.Id,
                destination.Id,
                destination.OutputRoot,
                clock.GetUtcNow().UtcDateTime);

            await jobs.AddAsync(job, cancellationToken);

            logger.LogInformation(
                "Job {Job} was queued for recording {Recording} without being asked for.",
                job.Id.Wire,
                recording.Wire);
        }

        events.Signal(AppEventName.EncodeJobs);

        logger.LogDebug(
            "{Queued} recording(s) that had ended were put in the encode queue without being asked for.",
            waiting.Count);

        return new EncodeIntake(waiting.Count, waiting.Count, EncodeUnaskedStanding.Settled, Automatically: true);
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

    private void NoLongerUnsettled()
    {
        if (told.Cleared(Unsettled, Guid.Empty))
        {
            logger.LogInformation("No recording waits any more on this machine settling where an artefact goes.");
        }
    }
}
