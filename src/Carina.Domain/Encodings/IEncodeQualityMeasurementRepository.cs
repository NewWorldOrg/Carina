namespace Carina.Domain.Encodings;

public interface IEncodeQualityMeasurementRepository
{
    Task<IReadOnlyList<EncodeQualityMeasurement>> ListNewestFirstAsync(
        EncodeQualityCase measured,
        CancellationToken cancellationToken);

    Task<EncodeQualityMeasurement?> LastMeasuredOfTheShapeAsync(
        EncodeQualityCase shape,
        CancellationToken cancellationToken);

    Task AddAsync(EncodeQualityMeasurement measurement, CancellationToken cancellationToken);
}
