using Carina.Domain.Recordings;
using Carina.Domain.Segments;
using Carina.Infrastructure.Persistence.Configurations;

using Microsoft.EntityFrameworkCore;

namespace Carina.Infrastructure.Persistence.Repositories;

public sealed class RecordingDetectionRepository(CarinaDbContext context) : IRecordingDetectionRepository
{
    public async Task<RecordingDetection?> FindAsync(RecordingId recording, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(recording);

        return await context.Set<RecordingDetection>()
            .AsNoTracking()
            .FirstOrDefaultAsync(detection => detection.RecordingId == recording, cancellationToken);
    }

    public async Task<SkippableRecordings> CountSkippableAsync(double threshold, CancellationToken cancellationToken)
    {
        string advert = nameof(SegmentKind.Break);
        string opening = nameof(SegmentKind.Opening);
        string ending = nameof(SegmentKind.Ending);
        string discarded = nameof(SegmentDetectionState.Discarded);

        Counted counted = await context.Database.SqlQuery<Counted>(
            $"""
            SELECT count(*)::integer AS recordings,
                   count(*) FILTER (WHERE has_break)::integer AS breaks,
                   count(*) FILTER (WHERE is_anime)::integer AS anime,
                   count(*) FILTER (WHERE is_anime AND has_opening)::integer AS openings,
                   count(*) FILTER (WHERE is_anime AND has_learned_opening)::integer AS learned_openings,
                   count(*) FILTER (WHERE is_anime AND has_ending)::integer AS endings,
                   count(*) FILTER (WHERE is_anime AND has_learned_ending)::integer AS learned_endings
            FROM recording
            CROSS JOIN LATERAL (
                SELECT recording.snapshot_genres @> jsonb_build_array(jsonb_build_object('kind', {AnimeGenre.AnimeKind}))
                    OR recording.snapshot_genres @> jsonb_build_array(jsonb_build_object('kind', {AnimeGenre.FilmKind}, 'sort', {AnimeGenre.AnimeFilmSort})) AS is_anime
            ) AS genre
            LEFT JOIN segment_detection AS detection ON detection.recording_id = recording.id AND detection.state <> {discarded}
            CROSS JOIN LATERAL (
                SELECT bool_or(kind = {advert}) AS has_break,
                       bool_or(kind = {opening}) AS has_opening,
                       bool_or(kind = {opening} AND probability < 1) AS has_learned_opening,
                       bool_or(kind = {ending}) AS has_ending,
                       bool_or(kind = {ending} AND probability < 1) AS has_learned_ending
                FROM (
                    SELECT stretch.value ->> 'kind' AS kind, coalesce((stretch.value ->> 'probability')::double precision, 1) AS probability
                    FROM jsonb_array_elements(detection.segments) WITH ORDINALITY AS stretch(value, place)
                    WHERE stretch.place < jsonb_array_length(detection.segments)
                ) AS played
                WHERE probability >= {threshold}
            ) AS offered
            """).SingleAsync(cancellationToken);

        return new SkippableRecordings(
            counted.Recordings,
            counted.Breaks,
            new SkippableAnime(
                counted.Anime,
                new SkippableThemes(counted.Openings, counted.LearnedOpenings),
                new SkippableThemes(counted.Endings, counted.LearnedEndings)));
    }

    public async Task KeepAsync(RecordingDetection detection, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(detection);

        Guid recording = detection.RecordingId.Value;
        int version = detection.ModelVersion;
        string state = detection.State.ToString();
        string segments = SegmentJson.Written(detection.Segments);
        double cmShare = detection.CmShare;
        string snaps = SegmentJson.Written(detection.Snaps);
        int extraction = detection.ExtractionVersionNumber;
        DateTime catalogUntil = detection.CatalogUntil;
        DateTime detectedAt = detection.DetectedAt;
        int rules = detection.RulesVersion;
        TimeSpan? programmeFrom = detection.ProgrammeFrom;

        await context.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO segment_detection (recording_id, model_version, state, segments, cm_share, snaps, extraction_version, catalog_until, detected_at, rules_version, programme_from)
            VALUES ({recording}, {version}, {state}, {segments}::jsonb, {cmShare}, {snaps}::jsonb, {extraction}, {catalogUntil}, {detectedAt}, {rules}, {programmeFrom})
            ON CONFLICT (recording_id)
            DO UPDATE SET
                model_version = EXCLUDED.model_version,
                state = EXCLUDED.state,
                segments = EXCLUDED.segments,
                cm_share = EXCLUDED.cm_share,
                snaps = EXCLUDED.snaps,
                extraction_version = EXCLUDED.extraction_version,
                catalog_until = EXCLUDED.catalog_until,
                detected_at = EXCLUDED.detected_at,
                rules_version = EXCLUDED.rules_version,
                programme_from = EXCLUDED.programme_from
            """,
            cancellationToken);
    }

    private sealed record Counted(int Recordings, int Breaks, int Anime, int Openings, int LearnedOpenings, int Endings, int LearnedEndings);
}
