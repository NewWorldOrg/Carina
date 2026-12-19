using Carina.Domain.Base;

namespace Carina.Domain.Encodings;

public sealed record EncodeSetAsked(bool Automatically, int MostCores, EncodeSetDraft Draft);

public sealed record EncodeSetSettling
{
    private EncodeSetSettling(IReadOnlyList<EncodeSetRefusal> refusals, EncodeSetStanding? standing, EncodeSetAgreement? agreement)
    {
        Refusals = refusals;
        Standing = standing;
        Agreement = agreement;
    }

    public IReadOnlyList<EncodeSetRefusal> Refusals { get; }

    public EncodeSetStanding? Standing { get; }

    public EncodeSetAgreement? Agreement { get; }

    internal static EncodeSetSettling Refused(IReadOnlyList<EncodeSetRefusal> refusals) => new(refusals, null, null);

    internal static EncodeSetSettling Settled(EncodeSetStanding standing, EncodeSetAgreement? agreement) => new([], standing, agreement);
}

public sealed class EncodeSetDomainService(
    IEncodeAutoRunRepository rows,
    IEncodeProfileRepository profiles,
    IEncodeDestinationRepository destinations,
    IEncodeQualityMeasurementRepository measurements,
    IAtomicWrite writes)
{
    public async Task<EncodeSetStanding> ReadAsync(EncodeSetGround ground, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ground);

        EncodeSetPointer pointed = EncodeSets.Pointed(
            await destinations.ListAsync(cancellationToken),
            await profiles.ListAsync(cancellationToken));
        EncodeAutoRun? held = await rows.ReadAsync(cancellationToken);

        return new EncodeSetStanding(
            EncodeSets.Resolved(held?.Chosen, pointed, ground),
            EncodeSets.Rate(pointed),
            EncodeSetOffer.On(ground));
    }

    public Task<EncodeSetSettling> SettleAsync(
        EncodeSetAsked asked,
        EncodeSetGround ground,
        DateTime at,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(asked);
        ArgumentNullException.ThrowIfNull(ground);

        return writes.AllOrNothingAsync(
            async token =>
            {
                await rows.TakeTurnAsync(token);

                IReadOnlyList<EncodeDestination> placed = await destinations.ListAsync(token);
                IReadOnlyList<EncodeProfile> defined = await profiles.ListAsync(token);
                EncodeSetPointer pointed = EncodeSets.Pointed(placed, defined);
                EncodeSet standing = EncodeSets.Resolved((await rows.ReadAsync(token))?.Chosen, pointed, ground);
                EncodeSetOffer offer = EncodeSetOffer.On(ground);

                if (offer.WhatRefuses(asked.Draft, standing) is { Count: > 0 } refusals)
                {
                    return EncodeSetSettling.Refused(refusals);
                }

                EncodeSet set = asked.Draft.Over(standing);
                EncodeSetAgreement? agreement = EncodeSets.Agreed(
                    set,
                    ground.Held,
                    placed,
                    defined,
                    at,
                    await MeasuredAsync(set, pointed, ground, token));

                await rows.SaveAsync(EncodeAutoRun.Settled(asked.Automatically, asked.MostCores, set.AsChosen, at), token);
                await WriteAsync(agreement, token);

                EncodeRate rate = agreement is null ? EncodeSets.Rate(pointed) : EncodeRate.Of(agreement.Rows.Profile);

                return EncodeSetSettling.Settled(new EncodeSetStanding(set, rate, offer), agreement);
            },
            cancellationToken);
    }

    public Task<EncodeSetAgreement?> AgreeAsync(EncodeSetGround ground, DateTime at, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ground);

        return writes.AllOrNothingAsync(
            async token =>
            {
                await rows.TakeTurnAsync(token);

                return await AgreeInTurnAsync(ground, at, token);
            },
            cancellationToken);
    }

    public Task<EncodeSetAgreement?> MeasuredAsync(
        EncodeQualityMeasurement measurement,
        EncodeSetGround ground,
        DateTime at,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(measurement);
        ArgumentNullException.ThrowIfNull(ground);

        return writes.AllOrNothingAsync(
            async token =>
            {
                await rows.TakeTurnAsync(token);
                await measurements.AddAsync(measurement, token);

                return measurement.Outcome is EncodeQualityOutcome.Measured ? await AgreeInTurnAsync(ground, at, token) : null;
            },
            cancellationToken);
    }

    private async Task<EncodeSetAgreement?> AgreeInTurnAsync(EncodeSetGround ground, DateTime at, CancellationToken cancellationToken)
    {
        IReadOnlyList<EncodeDestination> placed = await destinations.ListAsync(cancellationToken);
        IReadOnlyList<EncodeProfile> defined = await profiles.ListAsync(cancellationToken);
        EncodeSetPointer pointed = EncodeSets.Pointed(placed, defined);
        EncodeSet set = EncodeSets.Resolved((await rows.ReadAsync(cancellationToken))?.Chosen, pointed, ground);
        EncodeSetAgreement? agreement = EncodeSets.Agreed(
            set,
            ground.Held,
            placed,
            defined,
            at,
            await MeasuredAsync(set, pointed, ground, cancellationToken));

        await WriteAsync(agreement, cancellationToken);

        return agreement;
    }

    private async Task<int?> MeasuredAsync(
        EncodeSet set,
        EncodeSetPointer pointed,
        EncodeSetGround ground,
        CancellationToken cancellationToken)
        => EncodeSets.Measured(set, ground) is { IsMeasured: true } measured
            ? EncodeQualityStandings.InUse(
                await measurements.ListNewestFirstAsync(measured, cancellationToken),
                await measurements.LastMeasuredOfTheShapeAsync(measured, cancellationToken),
                pointed.Profile is { } standing && set.IsWhatEncodesWith(standing) ? standing.VaapiRateControl : null)
            : null;

    private async Task WriteAsync(EncodeSetAgreement? agreement, CancellationToken cancellationToken)
    {
        if (agreement is null)
        {
            return;
        }

        if (agreement.NewProfile is { } profile)
        {
            await profiles.AddAsync(profile, cancellationToken);
        }

        foreach (EncodeProfile retired in agreement.ProfilesRetired)
        {
            await profiles.SaveAsync(retired, cancellationToken);
        }

        if (agreement.NewDestination is { } destination)
        {
            await destinations.AddAsync(destination, cancellationToken);
        }

        foreach (EncodeDestination retired in agreement.DestinationsRetired)
        {
            await destinations.SaveAsync(retired, cancellationToken);
        }
    }
}
