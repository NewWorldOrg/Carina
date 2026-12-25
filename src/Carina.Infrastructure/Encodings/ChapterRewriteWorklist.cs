using Carina.Domain.Encodings;
using Carina.Domain.Recordings;
using Carina.Domain.Segments;
using Carina.Infrastructure.Persistence;

using Microsoft.EntityFrameworkCore;

namespace Carina.Infrastructure.Encodings;

public sealed class ChapterRewriteWorklist(CarinaDbContext context) : IChapterRewriteWorklist
{
    public async Task<IReadOnlyList<ChapterRewriteSubject>> AwaitingAsync(
        DateTime rewrittenSince,
        IReadOnlyCollection<EncodeJobId> passedOver,
        int atMost,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(passedOver);
        ArgumentOutOfRangeException.ThrowIfLessThan(atMost, 1);

        EncodeJobId[] skipped = [.. passedOver];

        List<Row> rows = await (
                from job in Standing()
                join recording in context.Set<Recording>().AsNoTracking() on job.RecordingId equals recording.Id
                join detection in context.Set<RecordingDetection>().AsNoTracking() on recording.Id equals detection.RecordingId
                where job.Timeline != null
                      && (job.Chapters == null
                          || job.Chapters.ModelVersion != detection.ModelVersion
                          || job.Chapters.DecidedAt != detection.DetectedAt)
                      && !skipped.Contains(job.Id)
                      && !InHand().Any(other => other.RecordingId == job.RecordingId)
                      && !Rewritten().Any(scratch => scratch.JobId == job.Id && scratch.RemovedAt >= rewrittenSince)
                orderby detection.DetectedAt descending, job.Id
                select new Row(job, detection, Rewritten().Where(scratch => scratch.JobId == job.Id).Max(scratch => scratch.RemovedAt)))
            .Take(atMost)
            .ToListAsync(cancellationToken);

        return [.. rows.Select(row => new ChapterRewriteSubject(row.Job, row.Detection, row.LastRewrittenAt))];
    }

    private IQueryable<EncodeJob> Standing()
        => context.Set<EncodeJob>()
            .AsNoTracking()
            .Where(job => job.Status == EncodeJobStatus.Completed && job.ArtefactName != null && job.ReplacedAt == null);

    private IQueryable<EncodeJob> InHand()
        => context.Set<EncodeJob>()
            .AsNoTracking()
            .Where(job => job.Status == EncodeJobStatus.Queued || job.Status == EncodeJobStatus.Running);

    private IQueryable<EncodeScratchFile> Rewritten()
        => context.Set<EncodeScratchFile>()
            .AsNoTracking()
            .Where(scratch => scratch.Kind == EncodeScratchKind.ChapteredWork && scratch.Fate == EncodeScratchFate.BecameTheArtefact);

    private sealed record Row(EncodeJob Job, RecordingDetection Detection, DateTime? LastRewrittenAt);
}
