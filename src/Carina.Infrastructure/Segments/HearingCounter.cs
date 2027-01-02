using Carina.Domain.Integrity;
using Carina.Domain.Recordings;
using Carina.Domain.Segments;
using Carina.Infrastructure.Persistence;

using Microsoft.EntityFrameworkCore;

namespace Carina.Infrastructure.Segments;

public sealed class HearingCounter(CarinaDbContext context, IOutputRootMounts mounts, WordsHearingJob job) : IHearingCounter
{
    public async Task<HearingCounts> CountAsync(SpeechModel model, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(model);

        string name = model.Name;
        RecordingId[] passedOver = [.. job.PassedOver];

        var detected = await context.Set<Recording>()
            .AsNoTracking()
            .Where(recording => !passedOver.Contains(recording.Id)
                                && context.Set<LearningExtraction>().Any(record => record.RecordingId == recording.Id
                                                                                   && (record.State == LearningExtractionState.Done || record.State == LearningExtractionState.Partial))
                                && context.Set<RecordingDetection>().Any(detection => detection.RecordingId == recording.Id
                                                                                      && detection.RulesVersion >= SegmentRules.Version))
            .Select(recording => new
            {
                recording.OutputRoot,
                recording.FileName,
                IsHeard = context.Set<RecordingHearing>().Any(hearing => hearing.RecordingId == recording.Id
                                                                         && hearing.RulesVersion >= SegmentRules.Version
                                                                         && hearing.Model == name),
            })
            .ToListAsync(cancellationToken);
        bool[] hearable = [.. detected.Where(recording => WordsHearingJob.SourceOf(mounts, recording.OutputRoot, recording.FileName) is not null).Select(recording => recording.IsHeard)];

        return new HearingCounts(hearable.Length, hearable.Count(isHeard => isHeard));
    }
}
