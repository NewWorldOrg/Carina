using Carina.Domain.Encodings;
using Carina.Domain.Recordings;

using Microsoft.EntityFrameworkCore;

namespace Carina.Infrastructure.Persistence.Repositories;

public sealed class EncodePaceReader(CarinaDbContext context) : IEncodePaceReader
{
    public async Task<EncodePace> ReadAsync(DateTime finishedSince, EncodeProfileId? madeWith, CancellationToken cancellationToken)
    {
        List<HeldWaiting> waiting = await context.Set<EncodeJob>()
            .AsNoTracking()
            .Where(job => job.Status == EncodeJobStatus.Queued || job.Status == EncodeJobStatus.Running)
            .Join(
                context.Set<Recording>().AsNoTracking(),
                job => job.RecordingId,
                recording => recording.Id,
                (job, recording) => new HeldWaiting(
                    job.Id,
                    recording.WrittenDurationMs,
                    job.Status == EncodeJobStatus.Running && job.Headway != null ? job.Headway.Portion : null))
            .ToListAsync(cancellationToken);

        return new EncodePace(
            [.. waiting.Select(each => new EncodeWaitingLength(each.Job, TimeSpan.FromMilliseconds(each.WrittenMs), each.Done))],
            madeWith is null ? [] : await FinishedAsync(finishedSince, madeWith, cancellationToken));
    }

    private async Task<IReadOnlyList<EncodeFinishedPace>> FinishedAsync(
        DateTime finishedSince,
        EncodeProfileId madeWith,
        CancellationToken cancellationToken)
    {
        List<HeldFinished> finished = await context.Set<EncodeJob>()
            .AsNoTracking()
            .Where(job => job.Status == EncodeJobStatus.Completed && job.ProfileId == madeWith)
            .Where(job => job.StartedAt != null && job.EndedAt != null && job.EndedAt >= finishedSince)
            .Join(
                context.Set<Recording>().AsNoTracking(),
                job => job.RecordingId,
                recording => recording.Id,
                (job, recording) => new HeldFinished(job.Id, recording.WrittenDurationMs, job.StartedAt!.Value, job.EndedAt!.Value))
            .ToListAsync(cancellationToken);

        return [.. finished.Select(each => new EncodeFinishedPace(each.Job, TimeSpan.FromMilliseconds(each.WrittenMs), each.Ended - each.Started))];
    }

    private sealed record HeldWaiting(EncodeJobId Job, long WrittenMs, double? Done);

    private sealed record HeldFinished(EncodeJobId Job, long WrittenMs, DateTime Started, DateTime Ended);
}
