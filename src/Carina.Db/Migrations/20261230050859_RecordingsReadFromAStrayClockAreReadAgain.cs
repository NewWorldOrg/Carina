using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Carina.Db.Migrations;

public partial class RecordingsReadFromAStrayClockAreReadAgain : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.Sql(
            """
            WITH read_again AS (
                UPDATE segment_extraction AS extraction
                SET state = 'Waiting', failure = NULL, failure_reason = NULL, failures = 0
                FROM recording
                WHERE recording.id = extraction.recording_id
                  AND recording.recording_outcome IS NOT NULL
                  AND extraction.state = 'Failed'
                  AND extraction.failure_reason LIKE 'No frame came with the first%'
                  AND NOT EXISTS (
                      SELECT 1 FROM encode_job WHERE encode_job.recording_id = recording.id AND encode_job.status = 'Completed')
                RETURNING extraction.recording_id)
            UPDATE recording
            SET caption_state = CASE caption_state WHEN 'Ready' THEN 'Pending' ELSE caption_state END,
                captions_made_at = CASE caption_state WHEN 'Ready' THEN NULL ELSE captions_made_at END,
                caption_pictures = NULL,
                data_broadcast_state = CASE data_broadcast_state WHEN 'Made' THEN 'Coming' ELSE data_broadcast_state END,
                data_broadcast_made_at = CASE data_broadcast_state WHEN 'Made' THEN NULL ELSE data_broadcast_made_at END,
                data_broadcast_modules = NULL
            FROM read_again
            WHERE recording.id = read_again.recording_id;
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);
    }
}
