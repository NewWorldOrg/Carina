using Carina.Domain.Encodings;

namespace Carina.TestSupport;

public sealed class HeldEncodeQualityMeasurements : IEncodeQualityMeasurementRepository
{
    public List<EncodeQualityMeasurement> Measurements { get; } = [];

    public Task<IReadOnlyList<EncodeQualityMeasurement>> ListNewestFirstAsync(
        EncodeQualityCase measured,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<EncodeQualityMeasurement> listed =
        [
            .. Measurements
                .Select((measurement, written) => (measurement, written))
                .Where(each => each.measurement.Case.Equals(measured))
                .OrderByDescending(each => each.measurement.MeasuredAt)
                .ThenByDescending(each => each.written)
                .Select(each => each.measurement),
        ];

        return Task.FromResult(listed);
    }

    public Task<EncodeQualityMeasurement?> LastMeasuredOfTheShapeAsync(EncodeQualityCase shape, CancellationToken cancellationToken)
        => Task.FromResult(
            Measurements
                .Select((measurement, written) => (measurement, written))
                .Where(each => each.measurement.Outcome is EncodeQualityOutcome.Measured && each.measurement.Case.IsOfTheShapeOf(shape))
                .OrderByDescending(each => each.measurement.MeasuredAt)
                .ThenByDescending(each => each.written)
                .Select(each => each.measurement)
                .FirstOrDefault());

    public Task AddAsync(EncodeQualityMeasurement measurement, CancellationToken cancellationToken)
    {
        Measurements.Add(measurement);

        return Task.CompletedTask;
    }
}
