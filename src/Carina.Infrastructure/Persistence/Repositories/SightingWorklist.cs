using Carina.Domain.Recordings;
using Carina.Domain.Segments;

using Microsoft.EntityFrameworkCore;

namespace Carina.Infrastructure.Persistence.Repositories;

public sealed class SightingWorklist(CarinaDbContext context) : ISightingWorklist
{
    public async Task<IReadOnlyList<AwaitedSighting>> AwaitingAsync(
        int readerVersion,
        IReadOnlyCollection<RecordingId> passedOver,
        IReadOnlyCollection<RecordingId> triedAgain,
        int skip,
        int atMost,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(passedOver);
        ArgumentNullException.ThrowIfNull(triedAgain);

        RecordingId[] skipped = [.. passedOver];
        RecordingId[] tried = [.. triedAgain];

        return await context.Set<LearningExtraction>()
            .AsNoTracking()
            .Where(record => record.State == LearningExtractionState.Done || record.State == LearningExtractionState.Partial)
            .Where(record => !skipped.Contains(record.RecordingId))
            .Join(
                context.Set<RecordingDetection>().Where(detection => detection.RulesVersion >= SegmentRules.Version),
                record => record.RecordingId,
                detection => detection.RecordingId,
                (record, detection) => new { record, detection.DetectedAt })
            .Where(detected => !context.Set<RecordingSighting>().Any(sighting => sighting.RecordingId == detected.record.RecordingId
                                                                                 && sighting.RulesVersion >= SegmentRules.Version
                                                                                 && sighting.ReaderVersion == readerVersion
                                                                                 && sighting.DetectedAt == detected.DetectedAt
                                                                                 && (sighting.FailedPlaces == 0 || tried.Contains(sighting.RecordingId))))
            .Join(context.Set<Recording>().AsNoTracking(), detected => detected.record.RecordingId, recording => recording.Id, (detected, recording) => new { recording, detected.record, detected.DetectedAt })
            .OrderByDescending(awaited => awaited.record.Programme.RecordingStartedAt)
            .ThenBy(awaited => awaited.record.RecordingId)
            .Skip(skip)
            .Take(atMost)
            .Select(awaited => new AwaitedSighting(awaited.recording, awaited.record, awaited.DetectedAt))
            .ToListAsync(cancellationToken);
    }
}
