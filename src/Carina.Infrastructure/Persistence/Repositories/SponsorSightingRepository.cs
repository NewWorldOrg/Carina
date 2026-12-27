using Carina.Domain.Recordings;
using Carina.Domain.Segments;

using Microsoft.EntityFrameworkCore;

namespace Carina.Infrastructure.Persistence.Repositories;

public sealed class SponsorSightingRepository(CarinaDbContext context) : ISponsorSightingRepository
{
    public async Task<IReadOnlyList<SponsorSighting>> ListAsync(RecordingId recording, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(recording);

        return await context.Set<SponsorSighting>()
            .AsNoTracking()
            .Where(sighting => sighting.RecordingId == recording)
            .OrderBy(sighting => sighting.Starts)
            .ThenBy(sighting => sighting.Ends)
            .ThenBy(sighting => sighting.ReaderVersion)
            .ToListAsync(cancellationToken);
    }

    public async Task<RecordingSighting?> FindFinishedAsync(RecordingId recording, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(recording);

        return await context.Set<RecordingSighting>()
            .AsNoTracking()
            .FirstOrDefaultAsync(sighting => sighting.RecordingId == recording, cancellationToken);
    }

    public async Task KeepAsync(SponsorSighting sighting, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sighting);

        await context.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO segment_sponsor_sighting (recording_id, starts, ends, reader_version, shows_sponsors, seen_at)
            VALUES ({sighting.RecordingId.Value}, {sighting.Starts}, {sighting.Ends}, {sighting.ReaderVersion}, {sighting.ShowsSponsors}, {sighting.SeenAt})
            ON CONFLICT (recording_id, starts, ends, reader_version)
            DO UPDATE SET shows_sponsors = EXCLUDED.shows_sponsors, seen_at = EXCLUDED.seen_at
            """,
            cancellationToken);
    }

    public async Task FinishAsync(RecordingSighting sighting, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sighting);

        await context.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO segment_sighting (recording_id, rules_version, reader_version, letters_at, finished_at, detected_at, failed_places)
            VALUES ({sighting.RecordingId.Value}, {sighting.RulesVersion}, {sighting.ReaderVersion}, {sighting.LettersAt}, {sighting.FinishedAt}, {sighting.DetectedAt}, {sighting.FailedPlaces})
            ON CONFLICT (recording_id)
            DO UPDATE SET
                rules_version = EXCLUDED.rules_version,
                reader_version = EXCLUDED.reader_version,
                letters_at = EXCLUDED.letters_at,
                finished_at = EXCLUDED.finished_at,
                detected_at = EXCLUDED.detected_at,
                failed_places = EXCLUDED.failed_places
            """,
            cancellationToken);
    }
}
