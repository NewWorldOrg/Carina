using Carina.Api.Common;
using Carina.Domain.Driver;
using Carina.Domain.Encodings;
using Carina.Domain.Recordings;
using Carina.Infrastructure.Encodings;

using Puppis.Contracts;

namespace Carina.Api.Services;

public sealed class EncodeDestinationService(
    IEncodeDestinationRepository destinations,
    IEncodeProfileRepository profiles,
    EncodeDefinitionDomainService definitions,
    OutputRootDeclarations declared,
    EncodePlaces places,
    TimeProvider clock,
    ILogger<EncodeDestinationService> logger)
{
    public async Task<ServiceResult<IReadOnlyList<EncodeDestination>>> ListAsync(CancellationToken cancellationToken)
        => ServiceResult<IReadOnlyList<EncodeDestination>>.Success(await destinations.ListAsync(cancellationToken));

    public async Task<ServiceResult<EncodeDestination, EncodingFailure>> DefineAsync(
        EncodeDestinationDraft draft,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(draft);

        ServiceResult<IReadOnlyList<EncodeRefusal>, EncodingFailure> weighed = await WeighedAsync(draft, cancellationToken);

        if (!weighed.IsSuccess)
        {
            return Failure<EncodeDestination>(weighed.ErrorMessage!, weighed.ErrorType);
        }

        if (weighed.Data is { Count: > 0 } refusals)
        {
            return Failure<EncodeDestination>(EncodeRefusals.Describe(refusals), EncodingFailure.Refused);
        }

        EncodeDestination destination = EncodeDestination.Define(
            EncodeDestinationId.New(),
            new EncodeLabel(draft.Label!),
            new OutputRoot(draft.OutputRoot!),
            draft.DefaultProfileId!,
            clock.GetUtcNow().UtcDateTime);

        await destinations.AddAsync(destination, cancellationToken);
        Told("defined", destination);

        return ServiceResult<EncodeDestination, EncodingFailure>.Success(destination);
    }

    public async Task<ServiceResult<EncodeDestination, EncodingFailure>> ReviseAsync(
        EncodeDestinationId id,
        EncodeDestinationDraft draft,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(id);
        ArgumentNullException.ThrowIfNull(draft);

        if (await destinations.FindAsync(id, cancellationToken) is not { } destination)
        {
            return Missing<EncodeDestination>(id);
        }

        if (destination.IsRetired)
        {
            return Failure<EncodeDestination>(EncodeSaying.Retired(destination), EncodingFailure.AlreadyRetired);
        }

        ServiceResult<IReadOnlyList<EncodeRefusal>, EncodingFailure> weighed = await WeighedAsync(draft, cancellationToken);

        if (!weighed.IsSuccess)
        {
            return Failure<EncodeDestination>(weighed.ErrorMessage!, weighed.ErrorType);
        }

        if (weighed.Data is { Count: > 0 } refusals)
        {
            return Failure<EncodeDestination>(EncodeRefusals.Describe(refusals), EncodingFailure.Refused);
        }

        if (await definitions.UnderwayWithAsync(id, cancellationToken) is { } underway)
        {
            return Failure<EncodeDestination>(
                EncodeSaying.Underway("Destination", destination.Id.Wire, underway),
                EncodingFailure.StillInFlight);
        }

        destination.Revise(new EncodeLabel(draft.Label!), new OutputRoot(draft.OutputRoot!), draft.DefaultProfileId!);
        await destinations.SaveAsync(destination, cancellationToken);
        Told("changed", destination);

        return ServiceResult<EncodeDestination, EncodingFailure>.Success(destination);
    }

    public async Task<ServiceResult<EncodeDefinitionRemoved, EncodingFailure>> RemoveAsync(
        EncodeDestinationId id,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(id);

        if (await destinations.FindAsync(id, cancellationToken) is not { } destination)
        {
            return Missing<EncodeDefinitionRemoved>(id);
        }

        EncodeDefinitionRemoval removal = await definitions.RemoveAsync(destination, clock.GetUtcNow().UtcDateTime, cancellationToken);

        switch (removal.Fate)
        {
            case EncodeDefinitionFate.Deleted:
                await destinations.RemoveAsync(destination, cancellationToken);

                return Gone(destination, new EncodeDefinitionRemoved(destination.Id.Value, EncodeRemoval.Deleted, null));

            case EncodeDefinitionFate.Retired:
                await destinations.SaveAsync(destination, cancellationToken);

                return Gone(destination, new EncodeDefinitionRemoved(destination.Id.Value, EncodeRemoval.Retired, destination.RetiredAt));

            default:
                return Refused<EncodeDefinitionRemoved>(destination, removal);
        }
    }

    private static ServiceResult<T, EncodingFailure> Refused<T>(EncodeDestination destination, EncodeDefinitionRemoval removal)
        => removal switch
        {
            { Underway: { } underway } => Failure<T>(
                EncodeSaying.Underway("Destination", destination.Id.Wire, underway),
                EncodingFailure.StillInFlight),
            { Refusal: EncodeDefinitionRefusal.TheLastOne } => Failure<T>(
                $"Destination {destination.Id.Wire} is the only one left, and a machine with nowhere to put an artefact encodes nothing; define the one that replaces it first.",
                EncodingFailure.TheLastOne),
            { Refusal: EncodeDefinitionRefusal.AlreadyRetired } => Failure<T>(EncodeSaying.Retired(destination), EncodingFailure.AlreadyRetired),
            _ => throw new InvalidOperationException($"A removal is refused for one of the reasons named, and this one came to {removal.Refusal}."),
        };

    private async Task<ServiceResult<IReadOnlyList<EncodeRefusal>, EncodingFailure>> WeighedAsync(
        EncodeDestinationDraft draft,
        CancellationToken cancellationToken)
    {
        DriverCall<IReadOnlyList<StorageRootDto>> roots = await declared.ReadAsync(cancellationToken);

        if (!roots.TryGetValue(out IReadOnlyList<StorageRootDto>? declaredRoots))
        {
            return ServiceResult<IReadOnlyList<EncodeRefusal>, EncodingFailure>.Failure(
                "The set of output roots cannot be read while the driver does not answer, so no destination is saved: "
                + (roots.Failure ?? roots.Problem?.Title ?? "the driver answered without saying anything."),
                roots.Outcome is DriverCallOutcome.Unreachable ? EncodingFailure.DriverUnreachable : EncodingFailure.DriverRefused);
        }

        IReadOnlyList<EncodeProfile> defined = await profiles.ListAsync(cancellationToken);

        return ServiceResult<IReadOnlyList<EncodeRefusal>, EncodingFailure>.Success(EncodeValidation.WhatRefusesTheDestination(
            draft,
            declaredRoots,
            places.Held,
            [.. defined.Where(profile => !profile.IsRetired).Select(profile => profile.Id)]));
    }

    private ServiceResult<EncodeDefinitionRemoved, EncodingFailure> Gone(EncodeDestination destination, EncodeDefinitionRemoved removed)
    {
        logger.LogInformation(
            "Encode destination {Destination} ({Label}) was taken away by request: {Removal}.",
            destination.Id.Wire,
            destination.Label.Value,
            removed.Removal);

        return ServiceResult<EncodeDefinitionRemoved, EncodingFailure>.Success(removed);
    }

    private void Told(string what, EncodeDestination destination)
        => logger.LogInformation(
            "Encode destination {Destination} was {What} by request as {Label}: output root {Root}, encoding with profile {Profile} unless another is asked for.",
            destination.Id.Wire,
            what,
            destination.Label.Value,
            destination.OutputRoot.Value,
            destination.DefaultProfileId.Wire);

    private static ServiceResult<T, EncodingFailure> Missing<T>(EncodeDestinationId id)
        => Failure<T>($"No destination {id.Wire} is defined.", EncodingFailure.NoSuchDestination);

    private static ServiceResult<T, EncodingFailure> Failure<T>(string saying, EncodingFailure failure)
        => ServiceResult<T, EncodingFailure>.Failure(saying, failure);
}
