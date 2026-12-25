using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Carina.Db.Migrations;

public partial class TheLengthOfARecordingReachesItsEnd : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.Sql(
            """
            UPDATE recording
            SET written_duration_ms = floor(extract(epoch FROM LEAST(aborted_at, expected_window_end) - started_at_actual) * 1000)::bigint
            WHERE recording_outcome IS NOT NULL
              AND aborted_at IS NOT NULL
              AND resume_count = 0
              AND gaps = '[]'::jsonb
              AND NOT outcome_detail @> '[{"fault": "StoppedByHand"}]'::jsonb
              AND LEAST(aborted_at, expected_window_end) - started_at_actual > written_duration_ms * interval '1 millisecond'
              AND LEAST(aborted_at, expected_window_end) - started_at_actual <= written_duration_ms * interval '1 millisecond' + interval '11 seconds';
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);
    }
}
