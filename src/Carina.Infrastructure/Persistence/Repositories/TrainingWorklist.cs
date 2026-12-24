using Carina.Domain.Segments;

using Microsoft.EntityFrameworkCore;

namespace Carina.Infrastructure.Persistence.Repositories;

public sealed class TrainingWorklist(CarinaDbContext context) : ITrainingWorklist
{
    public async Task<IReadOnlyList<LearningCandidate>> CandidatesAsync(CancellationToken cancellationToken)
    {
        var read = await context.Set<LearningExtraction>()
            .AsNoTracking()
            .Where(record => record.State == LearningExtractionState.Done && record.ReadThrough > TimeSpan.Zero)
            .Select(record => new { record.RecordingId, record.Programme, record.ReadThrough })
            .ToListAsync(cancellationToken);

        return
        [
            .. read
                .Where(record => record.Programme.IsAnime)
                .Select(record => new LearningCandidate(record.Programme.MemberAs(record.RecordingId), record.ReadThrough)),
        ];
    }
}
