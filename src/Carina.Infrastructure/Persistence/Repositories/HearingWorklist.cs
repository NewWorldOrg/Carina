using Carina.Domain.Recordings;
using Carina.Domain.Segments;

using Microsoft.EntityFrameworkCore;

namespace Carina.Infrastructure.Persistence.Repositories;

public sealed class HearingWorklist(CarinaDbContext context) : IHearingWorklist
{
    public async Task<IReadOnlyList<AwaitedHearing>> AwaitingAsync(
        string model,
        IReadOnlyCollection<RecordingId> passedOver,
        IReadOnlyCollection<RecordingId> triedAgain,
        int skip,
        int atMost,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(model);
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
            .Where(detected => !context.Set<RecordingHearing>().Any(hearing => hearing.RecordingId == detected.record.RecordingId
                                                                               && hearing.RulesVersion >= SegmentRules.Version
                                                                               && hearing.Model == model
                                                                               && hearing.DetectedAt == detected.DetectedAt
                                                                               && (hearing.FailedPlaces == 0 || tried.Contains(hearing.RecordingId))))
            .Join(context.Set<Recording>().AsNoTracking(), detected => detected.record.RecordingId, recording => recording.Id, (detected, recording) => new { recording, detected.record, detected.DetectedAt })
            .OrderByDescending(awaited => awaited.record.Programme.RecordingStartedAt)
            .ThenBy(awaited => awaited.record.RecordingId)
            .Skip(skip)
            .Take(atMost)
            .Select(awaited => new AwaitedHearing(awaited.recording, awaited.record, awaited.DetectedAt))
            .ToListAsync(cancellationToken);
    }
}
