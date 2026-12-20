using Carina.Api.Common;
using Carina.Domain.Encodings;
using Carina.Domain.Events;
using Carina.Domain.Machines;
using Carina.Infrastructure.Encodings;

using Puppis.Contracts;

namespace Carina.Api.Services;

public sealed record EncodeAutoRunReading(
    EncodeAutoRunStanding Standing,
    EncodeUnaskedStanding WhereArtefactsGo,
    EncodeSetStanding Set,
    EncodeEncoder? ResolvedEncoder,
    EncodeQualityStanding Quality,
    EncodeFallingBehind? FallingBehind);

public sealed class EncodeAutoRunService(
    IEncodeAutoRunReader standings,
    EncodeSetDomainService sets,
    EncodeSetGroundReader ground,
    EncodeQualityDomainService quality,
    EncodeQualityInHand measuring,
    IEncodePaceReader pace,
    MachineSettings machine,
    IAppEventPublisher events,
    TimeProvider clock,
    ILogger<EncodeAutoRunService> logger)
{
    public const string NothingToMeasure =
        "The encoder these settings run on is the baseline's own kind, or nothing here can encode them, so there is nothing to measure.";

    public async Task<ServiceResult<EncodeAutoRunReading>> ReadAsync(CancellationToken cancellationToken)
    {
        EncodeSetGround stoodOn = await ground.ReadAsync(cancellationToken);

        return ServiceResult<EncodeAutoRunReading>.Success(await ReadingAsync(
            await sets.ReadAsync(stoodOn, cancellationToken),
            stoodOn,
            cancellationToken));
    }

    public async Task<ServiceResult<EncodeAutoRunReading>> MeasureAgainAsync(CancellationToken cancellationToken)
    {
        EncodeSetGround stoodOn = await ground.ReadAsync(cancellationToken);
        EncodeSetStanding standing = await sets.ReadAsync(stoodOn, cancellationToken);
        EncodeQualityCase? measured = EncodeSets.Measured(standing.Set, stoodOn);
        EncodeQualityAsking asking = await quality.AskAsync(measured, cancellationToken);

        if (asking is EncodeQualityAsking.NothingToMeasure)
        {
            return ServiceResult<EncodeAutoRunReading>.Failure(NothingToMeasure);
        }

        logger.LogInformation(
            "The quality of {Codec} on the {Encoder} was asked to be measured again ({Asking}); it is measured when nothing records, plays or encodes.",
            measured?.Codec,
            measured?.Encoder,
            asking);

        return ServiceResult<EncodeAutoRunReading>.Success(await ReadingAsync(standing, stoodOn, cancellationToken));
    }

    public async Task<ServiceResult<EncodeAutoRunReading>> SettleAsync(
        bool? automatically,
        int? mostCores,
        EncodeSetDraft draft,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(draft);

        if (automatically is not { } running)
        {
            return ServiceResult<EncodeAutoRunReading>.Failure(
                "automatically: expected whether a recording that ends is queued for encoding without anyone asking.");
        }

        if (mostCores is not { } cores)
        {
            return ServiceResult<EncodeAutoRunReading>.Failure(
                "mostCores: expected how many of this machine's cores a run may take.");
        }

        if (!EncodeAutoRun.Fits(cores, machine))
        {
            return ServiceResult<EncodeAutoRunReading>.Failure(
                $"mostCores: expected a whole number of cores from {EncodeAutoRun.FewestCores} to {Cores}, "
                + "which is how many this machine has.");
        }

        EncodeSetGround stoodOn = await ground.ReadAsync(cancellationToken);
        EncodeSetSettling settled = await sets.SettleAsync(
            new EncodeSetAsked(running, cores, draft),
            stoodOn,
            Now(),
            cancellationToken);

        if (settled.Standing is not { } standing)
        {
            return ServiceResult<EncodeAutoRunReading>.Failure(EncodeRefusals.Describe(settled.Refusals));
        }

        events.Signal(AppEventName.EncodeJobs);
        logger.LogInformation(
            "Encoding a recording that ends without being asked was turned {Switch}; a run may take {Cores} of this machine's core(s) and makes {Codec} at {Resolution}, {Deinterlace}, on the encoder chosen as {Encoder}, into output root {Root}. {Written} row(s) were written to say so and {Retired} that said otherwise were retired.",
            running ? "on" : "off",
            cores,
            standing.Set.Codec,
            standing.Set.Resolution,
            standing.Set.Deinterlace,
            standing.Set.Encoder,
            standing.Set.OutputRoot?.Value ?? "(none held)",
            Written(settled.Agreement),
            Retired(settled.Agreement));

        return ServiceResult<EncodeAutoRunReading>.Success(await ReadingAsync(standing, stoodOn, cancellationToken));
    }

    public int Cores => EncodeAutoRun.CoresOn(machine);

    private static int Written(EncodeSetAgreement? agreed)
        => (agreed?.NewProfile is null ? 0 : 1) + (agreed?.NewDestination is null ? 0 : 1);

    private static int Retired(EncodeSetAgreement? agreed)
        => (agreed?.ProfilesRetired.Count ?? 0) + (agreed?.DestinationsRetired.Count ?? 0);

    private async Task<EncodeAutoRunReading> ReadingAsync(EncodeSetStanding set, EncodeSetGround stoodOn, CancellationToken cancellationToken)
    {
        EncodeQualityCase? measured = EncodeSets.Measured(set.Set, stoodOn);
        EncodeQualityStanding standing = await quality.ReadAsync(
            measured,
            measured is not null && measured.Equals(measuring.Measuring),
            set.Set.GoesInto(stoodOn.Held),
            cancellationToken);
        EncodePace paced = await pace.ReadAsync(EncodeFallingBehinds.FinishedSince(Now()), cancellationToken);

        return new EncodeAutoRunReading(
            await standings.ReadAsync(cancellationToken),
            set.WhereArtefactsGo,
            set,
            measured?.Encoder,
            standing,
            EncodeFallingBehinds.Of(EncodeFallingBehinds.SecondsPerMinute(standing), paced));
    }

    private DateTime Now() => clock.GetUtcNow().UtcDateTime;
}
