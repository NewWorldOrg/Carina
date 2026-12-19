using Carina.Domain.Encodings;
using Carina.Domain.Recordings;

using Microsoft.Extensions.Logging;

namespace Carina.Infrastructure.Encodings;

public enum EncodeQualityLook
{
    NothingIsDue = 1,

    NowhereToWork = 2,

    TheMachineIsBusy = 3,

    AnotherIsMeasuring = 4,

    StillNoSample = 5,

    Written = 6,
}

public sealed class EncodeQualityRound(
    EncodeSetDomainService sets,
    EncodeQualityDomainService quality,
    EncodeSetGroundReader grounds,
    IBusynessReader busyness,
    IEncodeJobRepository jobs,
    EncodeQualityMeasurer measurer,
    EncodeQualityInHand inHand,
    TimeProvider clock,
    ILogger<EncodeQualityRound> logger)
{
    private static readonly EncodeJobQuery InHand =
        EncodeJobQuery.For([EncodeJobStatus.Queued, EncodeJobStatus.Running], null, 1, 1)
        ?? throw new InvalidOperationException("The jobs in hand are asked for by a query that reads.");

    public async Task<EncodeQualityLook> LookAsync(CancellationToken cancellationToken)
    {
        EncodeSetGround ground = await grounds.ReadAsync(cancellationToken);
        EncodeSetStanding standing = await sets.ReadAsync(ground, cancellationToken);

        if (EncodeSets.Measured(standing.Set, ground) is not { } measured || !await quality.IsDueAsync(measured, cancellationToken))
        {
            return EncodeQualityLook.NothingIsDue;
        }

        if (standing.Set.OutputRoot is not { } root || !standing.Set.GoesInto(ground.Held))
        {
            return EncodeQualityLook.NowhereToWork;
        }

        if (await IsBusyAsync(cancellationToken))
        {
            return EncodeQualityLook.TheMachineIsBusy;
        }

        if (!inHand.Begin(measured, root))
        {
            return EncodeQualityLook.AnotherIsMeasuring;
        }

        try
        {
            return await MeasuredAsync(measured, root, ground, cancellationToken);
        }
        finally
        {
            inHand.End();
        }
    }

    private async Task<EncodeQualityLook> MeasuredAsync(
        EncodeQualityCase measured,
        OutputRoot root,
        EncodeSetGround ground,
        CancellationToken cancellationToken)
    {
        EncodeQualityMeasurement measurement = await measurer.MeasureAsync(measured, root, cancellationToken);

        if (measurement.Outcome is EncodeQualityOutcome.NoSample && await quality.SaysNoSampleAsync(measured, cancellationToken))
        {
            return EncodeQualityLook.StillNoSample;
        }

        EncodeSetAgreement? agreed = await sets.MeasuredAsync(measurement, ground, Now(), cancellationToken);

        Told(measurement, agreed);

        return EncodeQualityLook.Written;
    }

    private async Task<bool> IsBusyAsync(CancellationToken cancellationToken)
    {
        Busyness busy = await busyness.ReadAsync(Now(), cancellationToken);

        return busy.Recording || busy.Watching || (await jobs.ListAsync(InHand, cancellationToken)).Total > 0;
    }

    private void Told(EncodeQualityMeasurement measurement, EncodeSetAgreement? agreed)
    {
        if (measurement.Outcome is EncodeQualityOutcome.Failed)
        {
            logger.LogWarning(
                "Measuring the quality of {Codec} on the {Encoder} failed, and it is tried again in {Hours:0} hour(s) or when asked for: {Reason}",
                measurement.Codec,
                measurement.Encoder,
                EncodeQualityStandings.TriedAgainAfter.TotalHours,
                measurement.Reason);

            return;
        }

        if (measurement.Outcome is EncodeQualityOutcome.NoSample)
        {
            logger.LogInformation(
                "The quality of {Codec} on the {Encoder} was not measured, because no recording that ended is long enough to cut samples from; it is measured once one is.",
                measurement.Codec,
                measurement.Encoder);

            return;
        }

        logger.LogInformation(
            "The quality of {Codec} on the {Encoder} was measured: the value chosen is {Quantiser}, at {Ratio:0.00} of the baseline's size and {Seconds:0.0} second(s) for a minute of picture. {Written}",
            measurement.Codec,
            measurement.Encoder,
            measurement.Quantiser,
            measurement.SizeRatio,
            measurement.SecondsPerMinute,
            agreed is { NewProfile: { } profile }
                ? $"Jobs queued from now on encode with it, as profile {profile.Id.Wire}."
                : "The profile in use already encodes with it.");
    }

    private DateTime Now() => clock.GetUtcNow().UtcDateTime;
}
