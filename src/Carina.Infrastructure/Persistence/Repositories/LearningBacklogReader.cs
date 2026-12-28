using Carina.Domain.Recordings;
using Carina.Domain.Segments;

using Microsoft.EntityFrameworkCore;

namespace Carina.Infrastructure.Persistence.Repositories;

public sealed class LearningBacklogReader(CarinaDbContext context) : ILearningBacklog
{
    private static IQueryable<Recording> Awaiting(CarinaDbContext context)
    {
        int number = ExtractionVersion.Current.Number;
        ExtractionOrigin origin = ExtractionVersion.Current.Origin;
        IQueryable<LearningExtraction> records = context.Set<LearningExtraction>().AsNoTracking();

        return context.Set<Recording>()
            .AsNoTracking()
            .Where(recording => recording.Outcome != null
                                && recording.Outcome != RecordingOutcome.Failed
                                && (!records.Any(record => record.RecordingId == recording.Id)
                                    || records.Any(record => record.RecordingId == recording.Id
                                                             && (record.State == LearningExtractionState.Waiting
                                                                 || (record.State == LearningExtractionState.Failed
                                                                     && record.Failures <= LearningExtraction.MostRetries)
                                                                 || ((record.State == LearningExtractionState.Done
                                                                      || record.State == LearningExtractionState.Partial)
                                                                     && (record.Version!.Number != number || record.Version.Origin != origin))
                                                                 || (record.State == LearningExtractionState.Partial
                                                                     && record.UpdatedAt < recording.StoppedAtActual)))));
    }

    public async Task<IReadOnlyList<BackloggedRecording>> AwaitingAsync(
        IReadOnlyList<OutputRoot> withinReach,
        int skip,
        int atMost,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(withinReach);
        ArgumentOutOfRangeException.ThrowIfNegative(skip);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(atMost);

        OutputRoot[] reachable = [.. withinReach];
        List<Recording> recordings = await Awaiting(context)
            .Where(recording => reachable.Contains(recording.OutputRoot))
            .OrderByDescending(recording => recording.StartedAtActual)
            .ThenBy(recording => recording.Id)
            .Skip(skip)
            .Take(atMost)
            .ToListAsync(cancellationToken);
        RecordingId[] ids = [.. recordings.Select(recording => recording.Id)];
        Dictionary<RecordingId, LearningExtraction> records = await context.Set<LearningExtraction>()
            .AsNoTracking()
            .Where(record => ids.Contains(record.RecordingId))
            .ToDictionaryAsync(record => record.RecordingId, cancellationToken);

        return [.. recordings.Select(recording => new BackloggedRecording(recording, records.GetValueOrDefault(recording.Id)))];
    }

    public async Task<IReadOnlyList<UncaptionedRecording>> UncaptionedAsync(int skip, int atMost, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(skip);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(atMost);

        IQueryable<LearningDataBlock> blocks = context.Set<LearningDataBlock>().AsNoTracking();

        var read =
            from record in context.Set<LearningExtraction>().AsNoTracking()
            join recording in context.Set<Recording>().AsNoTracking() on record.RecordingId equals recording.Id
            where (record.State == LearningExtractionState.Done || record.State == LearningExtractionState.Partial)
                  && record.ReadThrough > TimeSpan.Zero
            select new
            {
                Record = record,
                recording.StartedAtActual,
                HasCaptions = recording.CaptionState == CaptionState.Ready && recording.CaptionsMadeAt != null,
                HasNone = recording.CaptionState == CaptionState.Absent,
                HoldsPresence = blocks.Any(block => block.RecordingId == record.RecordingId
                                                    && block.Kind == LearningDataKind.CaptionPresence
                                                    && block.Chunk == 0
                                                    && block.WrittenAt >= recording.CaptionsMadeAt
                                                    && block.WrittenAt >= record.UpdatedAt),
                HoldsLines = blocks.Any(block => block.RecordingId == record.RecordingId
                                                 && block.Kind == LearningDataKind.CaptionLines
                                                 && block.Chunk == 0
                                                 && block.WrittenAt >= recording.CaptionsMadeAt
                                                 && block.WrittenAt >= record.UpdatedAt),
                HeldLinesOnce = blocks.Any(block => block.RecordingId == record.RecordingId
                                                    && block.Kind == LearningDataKind.CaptionLines),
            };

        return await read
            .Where(found => (found.HasCaptions && (!found.HoldsPresence || !found.HoldsLines))
                            || (found.HasNone && !found.HeldLinesOnce))
            .OrderByDescending(found => found.StartedAtActual)
            .ThenBy(found => found.Record.RecordingId)
            .Skip(skip)
            .Take(atMost)
            .Select(found => new UncaptionedRecording(found.Record, found.HasCaptions, found.HasCaptions && !found.HoldsPresence))
            .ToListAsync(cancellationToken);
    }
}
