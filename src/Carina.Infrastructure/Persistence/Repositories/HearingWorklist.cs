using Carina.Domain.Recordings;
using Carina.Domain.Segments;

using Microsoft.EntityFrameworkCore;

namespace Carina.Infrastructure.Persistence.Repositories;

public sealed class HearingWorklist(CarinaDbContext context) : IHearingWorklist
{
    public async Task<IReadOnlyList<AwaitedHearing>> AwaitingAsync(
        string model,
        IReadOnlyCollection<RecordingId> passedOver,
        int skip,
        int atMost,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(model);
        ArgumentNullException.ThrowIfNull(passedOver);

        RecordingId[] skipped = [.. passedOver];

        return await context.Set<LearningExtraction>()
            .AsNoTracking()
            .Where(record => record.State == LearningExtractionState.Done || record.State == LearningExtractionState.Partial)
            .Where(record => !skipped.Contains(record.RecordingId)
                             && context.Set<RecordingDetection>().Any(detection => detection.RecordingId == record.RecordingId
                                                                                   && detection.RulesVersion >= SegmentRules.Version)
                             && !context.Set<RecordingHearing>().Any(hearing => hearing.RecordingId == record.RecordingId
                                                                                && hearing.RulesVersion >= SegmentRules.Version
                                                                                && hearing.Model == model))
            .Join(context.Set<Recording>().AsNoTracking(), record => record.RecordingId, recording => recording.Id, (record, recording) => new { recording, record })
            .OrderByDescending(awaited => awaited.record.Programme.RecordingStartedAt)
            .ThenBy(awaited => awaited.record.RecordingId)
            .Skip(skip)
            .Take(atMost)
            .Select(awaited => new AwaitedHearing(awaited.recording, awaited.record))
            .ToListAsync(cancellationToken);
    }
}
