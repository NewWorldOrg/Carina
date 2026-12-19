namespace Carina.Domain.Encodings;

public interface IEncodeQualityMeasurementRepository
{
    Task<IReadOnlyList<EncodeQualityMeasurement>> ListNewestFirstAsync(
        EncodeQualityCase measured,
        CancellationToken cancellationToken);

    Task AddAsync(EncodeQualityMeasurement measurement, CancellationToken cancellationToken);
}
