using System;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Carina.Db.Migrations;

public partial class AReservationSaysWhyItEndedWithoutARecording : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.AddColumn<string>(
            name: "ended_without",
            table: "reservation",
            type: "character varying(32)",
            maxLength: 32,
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "ended_without_at",
            table: "reservation",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "ended_without_gave_up_because",
            table: "reservation",
            type: "character varying(32)",
            maxLength: 32,
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "ended_without_recorded_instead",
            table: "reservation",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "ended_without_recorded_instead_title",
            table: "reservation",
            type: "character varying(512)",
            maxLength: 512,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "ended_without_tune_failure",
            table: "reservation",
            type: "character varying(32)",
            maxLength: 32,
            nullable: true);

        migrationBuilder.Sql(
            """
            UPDATE reservation AS refused
            SET state = 'Missed'
            WHERE refused.state IN ('Scheduled', 'Conflict')
              AND refused.recording_outcome IS NULL
              AND refused.started_at IS NULL
              AND refused.end_at + make_interval(secs => refused.margin_after) <= now()
              AND EXISTS (
                  SELECT 1
                  FROM reservation_outcome AS seat
                  WHERE seat.reservation_id = refused.id
                    AND seat.kind = 'Competing')
            """);

        migrationBuilder.Sql(
            """
            UPDATE reservation AS lost
            SET ended_without = 'Competing',
                ended_without_at = settled.occurred_at,
                ended_without_recorded_instead = won.id,
                ended_without_recorded_instead_title = won.snapshot_name
            FROM reservation_outcome AS settled
            LEFT JOIN reservation AS won ON won.id = (settled.recorded_instead ->> 0)::uuid
            WHERE settled.reservation_id = lost.id
              AND settled.kind = 'Competing'
              AND lost.state = 'Missed'
              AND lost.recording_outcome IS NULL
              AND lost.ended_without IS NULL
            """);

        migrationBuilder.Sql(
            """
            UPDATE reservation AS missed
            SET ended_without = CASE
                    WHEN given.gave_up_because = 'NotTransient' THEN 'TuneFailure'
                    WHEN given.gave_up_because IS NOT NULL THEN 'RecordingFailure'
                    WHEN tried.tune_failure IS NOT NULL THEN 'TuneFailure'
                    ELSE 'Missed'
                END,
                ended_without_tune_failure = CASE
                    WHEN given.gave_up_because = 'NotTransient' THEN given.tune_failure
                    ELSE tried.tune_failure
                END,
                ended_without_gave_up_because = given.gave_up_because,
                ended_without_at = settled.occurred_at
            FROM reservation_outcome AS settled
            LEFT JOIN LATERAL (
                SELECT line.gave_up_because, line.tune_failure
                FROM reservation_outcome AS line
                WHERE line.reservation_id = settled.reservation_id
                  AND line.kind = 'GaveUpRetrying'
                ORDER BY line.occurred_at DESC
                LIMIT 1) AS given ON true
            LEFT JOIN LATERAL (
                SELECT line.tune_failure
                FROM reservation_outcome AS line
                WHERE line.reservation_id = settled.reservation_id
                  AND line.kind IN ('TuneFailure', 'Retried')
                  AND line.tune_failure IS NOT NULL
                ORDER BY line.occurred_at DESC
                LIMIT 1) AS tried ON true
            WHERE settled.reservation_id = missed.id
              AND settled.kind = 'Missed'
              AND missed.state = 'Missed'
              AND missed.recording_outcome IS NULL
              AND missed.ended_without IS NULL
            """);

        migrationBuilder.Sql(
            """
            UPDATE reservation AS failed
            SET ended_without = 'RecordingFailure',
                ended_without_at = settled.occurred_at
            FROM reservation_outcome AS settled
            WHERE settled.reservation_id = failed.id
              AND settled.kind = 'RecordingFailure'
              AND failed.recording_outcome IN ('Failed')
              AND failed.ended_without IS NULL
            """);

        migrationBuilder.AddCheckConstraint(
            name: "ck_reservation_ended_without",
            table: "reservation",
            sql: "(ended_without IS NULL OR ended_without IN ('Competing', 'Missed', 'TuneFailure', 'RecordingFailure'))\nAND (ended_without_tune_failure IS NULL OR ended_without_tune_failure IN ('NoLock', 'NoData', 'IncompletePsi', 'StreamMismatch'))\nAND (ended_without_gave_up_because IS NULL\n     OR ended_without_gave_up_because IN ('NotTransient', 'PrecheckFailed', 'CandidateNeedsAttention', 'BroadcastOver', 'AttemptsSpent'))\nAND ((ended_without IS NULL) = (ended_without_at IS NULL))\nAND (ended_without IS NOT NULL\n     OR (ended_without_tune_failure IS NULL AND ended_without_gave_up_because IS NULL\n         AND ended_without_recorded_instead IS NULL))\nAND (ended_without IS DISTINCT FROM 'TuneFailure'\n     OR ended_without_tune_failure IS NOT NULL)\nAND (ended_without_gave_up_because IS NULL\n     OR ended_without = CASE ended_without_gave_up_because\n         WHEN 'NotTransient' THEN 'TuneFailure'\n         ELSE 'RecordingFailure'\n     END)\nAND (ended_without_recorded_instead IS NULL OR ended_without = 'Competing')\nAND ((ended_without_recorded_instead IS NULL) = (ended_without_recorded_instead_title IS NULL))\nAND (ended_without IS NULL\n     OR (recording_outcome IS NULL AND state = 'Missed')\n     OR (recording_outcome = 'Failed'\n         AND ended_without = 'RecordingFailure'))");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.DropCheckConstraint(
            name: "ck_reservation_ended_without",
            table: "reservation");

        migrationBuilder.DropColumn(
            name: "ended_without",
            table: "reservation");

        migrationBuilder.DropColumn(
            name: "ended_without_at",
            table: "reservation");

        migrationBuilder.DropColumn(
            name: "ended_without_gave_up_because",
            table: "reservation");

        migrationBuilder.DropColumn(
            name: "ended_without_recorded_instead",
            table: "reservation");

        migrationBuilder.DropColumn(
            name: "ended_without_recorded_instead_title",
            table: "reservation");

        migrationBuilder.DropColumn(
            name: "ended_without_tune_failure",
            table: "reservation");
    }
}
