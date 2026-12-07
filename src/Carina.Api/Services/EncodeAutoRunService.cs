using Carina.Api.Common;
using Carina.Domain.Encodings;
using Carina.Domain.Events;
using Carina.Domain.Machines;

using Puppis.Contracts;

namespace Carina.Api.Services;

public sealed record EncodeAutoRunReading(EncodeAutoRunStanding Standing, EncodeUnaskedStanding WhereArtefactsGo);

public sealed class EncodeAutoRunService(
    IEncodeAutoRunRepository rows,
    IEncodeAutoRunReader standings,
    IEncodeDestinationRepository destinations,
    IEncodeProfileRepository profiles,
    MachineSettings machine,
    IAppEventPublisher events,
    TimeProvider clock,
    ILogger<EncodeAutoRunService> logger)
{
    public async Task<ServiceResult<EncodeAutoRunReading>> ReadAsync(CancellationToken cancellationToken)
        => ServiceResult<EncodeAutoRunReading>.Success(await ReadingAsync(cancellationToken));

    public async Task<ServiceResult<EncodeAutoRunReading>> SettleAsync(
        bool? automatically,
        int? mostCores,
        CancellationToken cancellationToken)
    {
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

        await rows.SaveAsync(EncodeAutoRun.Settled(running, cores, Now()), cancellationToken);

        events.Signal(AppEventName.EncodeJobs);
        logger.LogInformation(
            "Encoding a recording that ends without being asked was turned {Switch}; a run may take {Cores} of this machine's core(s).",
            running ? "on" : "off",
            cores);

        return ServiceResult<EncodeAutoRunReading>.Success(await ReadingAsync(cancellationToken));
    }

    public int Cores => EncodeAutoRun.CoresOn(machine);

    private async Task<EncodeAutoRunReading> ReadingAsync(CancellationToken cancellationToken)
    {
        EncodeUnasked unasked = EncodeUnasked.Of(
            await destinations.ListAsync(cancellationToken),
            await profiles.ListAsync(cancellationToken));

        return new EncodeAutoRunReading(await standings.ReadAsync(cancellationToken), unasked.Standing);
    }

    private DateTime Now() => clock.GetUtcNow().UtcDateTime;
}
