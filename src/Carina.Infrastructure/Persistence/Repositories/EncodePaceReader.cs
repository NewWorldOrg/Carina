using Carina.Domain.Encodings;
using Carina.Domain.Recordings;

using Microsoft.EntityFrameworkCore;

namespace Carina.Infrastructure.Persistence.Repositories;

public sealed class EncodePaceReader(CarinaDbContext context) : IEncodePaceReader
{
    public async Task<EncodePace> ReadAsync(DateTime finishedSince, CancellationToken cancellationToken)
    {
        List<HeldWaiting> waiting = await context.Set<EncodeJob>()
            .AsNoTracking()
            .Where(job => job.Status == EncodeJobStatus.Queued)
            .Join(
                context.Set<Recording>().AsNoTracking(),
                job => job.RecordingId,
                recording => recording.Id,
                (job, recording) => new HeldWaiting(job.Id, recording.WrittenDurationMs))
            .ToListAsync(cancellationToken);

        List<HeldFinished> finished = await context.Set<EncodeJob>()
            .AsNoTracking()
            .Where(job => job.Status == EncodeJobStatus.Completed && job.StartedAt != null && job.EndedAt != null && job.EndedAt >= finishedSince)
            .Join(
                context.Set<Recording>().AsNoTracking(),
                job => job.RecordingId,
                recording => recording.Id,
                (job, recording) => new HeldFinished(job.Id, recording.WrittenDurationMs, job.StartedAt!.Value, job.EndedAt!.Value))
            .ToListAsync(cancellationToken);

        return new EncodePace(
            [.. waiting.Select(each => new EncodeWaitingLength(each.Job, TimeSpan.FromMilliseconds(each.WrittenMs)))],
            [.. finished.Select(each => new EncodeFinishedPace(each.Job, TimeSpan.FromMilliseconds(each.WrittenMs), each.Ended - each.Started))]);
    }

    private sealed record HeldWaiting(EncodeJobId Job, long WrittenMs);

    private sealed record HeldFinished(EncodeJobId Job, long WrittenMs, DateTime Started, DateTime Ended);
}
