namespace Carina.Domain.Encodings;

public enum EncodeQualityAsking
{
    Asked = 1,

    AlreadyAsked = 2,

    NothingToMeasure = 3,
}

public sealed class EncodeQualityDomainService(IEncodeQualityMeasurementRepository measurements, TimeProvider clock)
{
    public async Task<EncodeQualityStanding> ReadAsync(
        EncodeQualityCase? measured,
        bool measuring,
        bool placed,
        CancellationToken cancellationToken)
        => measured is { IsMeasured: true }
            ? EncodeQualityStandings.Of(
                measured,
                await measurements.ListNewestFirstAsync(measured, cancellationToken),
                measuring,
                placed,
                Now())
            : EncodeQualityStanding.NotMeasured;

    public async Task<bool> IsDueAsync(EncodeQualityCase? measured, CancellationToken cancellationToken)
        => measured is { IsMeasured: true }
            && EncodeQualityStandings.IsDue(measured, await measurements.ListNewestFirstAsync(measured, cancellationToken), Now());

    public async Task<bool> SaysNoSampleAsync(EncodeQualityCase measured, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(measured);

        IReadOnlyList<EncodeQualityMeasurement> newestFirst = await measurements.ListNewestFirstAsync(measured, cancellationToken);

        return newestFirst.FirstOrDefault() is { Outcome: EncodeQualityOutcome.NoSample };
    }

    public async Task<EncodeQualityAsking> AskAsync(EncodeQualityCase? measured, CancellationToken cancellationToken)
    {
        if (measured is not { IsMeasured: true })
        {
            return EncodeQualityAsking.NothingToMeasure;
        }

        IReadOnlyList<EncodeQualityMeasurement> newestFirst = await measurements.ListNewestFirstAsync(measured, cancellationToken);

        if (newestFirst.FirstOrDefault() is null or { Outcome: EncodeQualityOutcome.Asked })
        {
            return EncodeQualityAsking.AlreadyAsked;
        }

        await measurements.AddAsync(EncodeQualityMeasurement.Asked(measured, Now()), cancellationToken);

        return EncodeQualityAsking.Asked;
    }

    private DateTime Now() => clock.GetUtcNow().UtcDateTime;
}
