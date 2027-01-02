using Carina.Domain.Integrity;
using Carina.Domain.Recordings;
using Carina.Domain.Segments;
using Carina.Infrastructure.Persistence;
using Carina.Infrastructure.Recordings;

using Microsoft.EntityFrameworkCore;

namespace Carina.Infrastructure.Segments;

public sealed class HearingCounter(CarinaDbContext context, IOutputRootMounts mounts, BoundedDiskReads reads, WordsHearingJob job) : IHearingCounter
{
    public async Task<HearingCounts> CountAsync(SpeechModel model, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(model);

        string name = model.Name;
        RecordingId[] passedOver = [.. job.PassedOver];

        Detected[] detected = await context.Set<Recording>()
            .AsNoTracking()
            .Where(recording => !passedOver.Contains(recording.Id)
                                && context.Set<LearningExtraction>().Any(record => record.RecordingId == recording.Id
                                                                                   && (record.State == LearningExtractionState.Done || record.State == LearningExtractionState.Partial))
                                && context.Set<RecordingDetection>().Any(detection => detection.RecordingId == recording.Id
                                                                                      && detection.RulesVersion >= SegmentRules.Version))
            .Select(recording => new Detected(
                recording.OutputRoot,
                recording.FileName,
                context.Set<RecordingHearing>().Any(hearing => hearing.RecordingId == recording.Id
                                                               && hearing.RulesVersion >= SegmentRules.Version
                                                               && hearing.Model == name)))
            .ToArrayAsync(cancellationToken);
        List<Detected> hearable = [];

        foreach (Detected recording in detected)
        {
            if (await HeldSource.FindAsync(mounts, reads, recording.OutputRoot, recording.FileName, cancellationToken) is not null)
            {
                hearable.Add(recording);
            }
        }

        return new HearingCounts(hearable.Count, hearable.Count(recording => recording.IsHeard));
    }

    private sealed record Detected(OutputRoot OutputRoot, RecordingFileName FileName, bool IsHeard);
}
