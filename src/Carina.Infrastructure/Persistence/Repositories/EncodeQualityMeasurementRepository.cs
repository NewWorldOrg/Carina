using Carina.Domain.Encodings;

using Microsoft.EntityFrameworkCore;

namespace Carina.Infrastructure.Persistence.Repositories;

public sealed class EncodeQualityMeasurementRepository(CarinaDbContext context) : IEncodeQualityMeasurementRepository
{
    public async Task<IReadOnlyList<EncodeQualityMeasurement>> ListNewestFirstAsync(
        EncodeQualityCase measured,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(measured);

        return await context.Set<EncodeQualityMeasurement>()
            .AsNoTracking()
            .Where(measurement => measurement.FfmpegVersion == measured.FfmpegVersion
                                  && measurement.Revision == measured.Revision
                                  && measurement.Encoder == measured.Encoder
                                  && measurement.Codec == measured.Codec
                                  && measurement.Resolution == measured.Resolution
                                  && measurement.Deinterlace == measured.Deinterlace)
            .OrderByDescending(measurement => measurement.MeasuredAt)
            .ThenByDescending(measurement => measurement.Id)
            .ToListAsync(cancellationToken);
    }

    public async Task<EncodeQualityMeasurement?> LastMeasuredOfTheShapeAsync(
        EncodeQualityCase shape,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(shape);

        return await context.Set<EncodeQualityMeasurement>()
            .AsNoTracking()
            .Where(measurement => measurement.Outcome == EncodeQualityOutcome.Measured
                                  && measurement.Encoder == shape.Encoder
                                  && measurement.Codec == shape.Codec
                                  && measurement.Resolution == shape.Resolution
                                  && measurement.Deinterlace == shape.Deinterlace)
            .OrderByDescending(measurement => measurement.MeasuredAt)
            .ThenByDescending(measurement => measurement.Id)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task AddAsync(EncodeQualityMeasurement measurement, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(measurement);

        context.Add(measurement);

        await context.SaveChangesAsync(cancellationToken);
    }
}
