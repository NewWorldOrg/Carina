using Carina.Domain.Recordings;
using Carina.Domain.Segments;

using Microsoft.EntityFrameworkCore;

namespace Carina.Infrastructure.Persistence.Repositories;

public sealed class HeardWordsRepository(CarinaDbContext context) : IHeardWordsRepository
{
    public async Task<IReadOnlyList<HeardWords>> ListAsync(RecordingId recording, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(recording);

        return await context.Set<HeardWords>()
            .AsNoTracking()
            .Where(words => words.RecordingId == recording)
            .OrderBy(words => words.Starts)
            .ThenBy(words => words.Ends)
            .ThenBy(words => words.HeardAt)
            .ToListAsync(cancellationToken);
    }

    public async Task<RecordingHearing?> FindHearingAsync(RecordingId recording, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(recording);

        return await context.Set<RecordingHearing>()
            .AsNoTracking()
            .FirstOrDefaultAsync(hearing => hearing.RecordingId == recording, cancellationToken);
    }

    public async Task KeepAsync(HeardWords words, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(words);

        await context.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO segment_heard_words (recording_id, starts, ends, model, text, heard_at)
            VALUES ({words.RecordingId.Value}, {words.Starts}, {words.Ends}, {words.Model}, {words.Text}, {words.HeardAt})
            ON CONFLICT (recording_id, starts, ends, model)
            DO UPDATE SET text = EXCLUDED.text, heard_at = EXCLUDED.heard_at
            """,
            cancellationToken);
    }

    public async Task FinishAsync(RecordingHearing hearing, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(hearing);

        await context.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO segment_hearing (recording_id, rules_version, model, words_at, finished_at, detected_at, failed_places)
            VALUES ({hearing.RecordingId.Value}, {hearing.RulesVersion}, {hearing.Model}, {hearing.WordsAt}, {hearing.FinishedAt}, {hearing.DetectedAt}, {hearing.FailedPlaces})
            ON CONFLICT (recording_id)
            DO UPDATE SET
                rules_version = EXCLUDED.rules_version,
                model = EXCLUDED.model,
                words_at = EXCLUDED.words_at,
                finished_at = EXCLUDED.finished_at,
                detected_at = EXCLUDED.detected_at,
                failed_places = EXCLUDED.failed_places
            """,
            cancellationToken);
    }
}
