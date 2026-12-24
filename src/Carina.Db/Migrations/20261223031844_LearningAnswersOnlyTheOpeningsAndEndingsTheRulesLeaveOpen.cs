using System;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Carina.Db.Migrations;

public partial class LearningAnswersOnlyTheOpeningsAndEndingsTheRulesLeaveOpen : Migration
{
    private const string TakeTheTables = "LOCK TABLE segment_model_version, segment_learning_round, segment_detection IN ACCESS EXCLUSIVE MODE";

    private const string KeepOneDetectionOfEachRecording =
        """
        DELETE FROM segment_detection AS spare
        USING (
            SELECT DISTINCT ON (detection.recording_id) detection.recording_id, detection.model_version
            FROM segment_detection AS detection
            JOIN segment_model_version AS version ON version.number = detection.model_version
            ORDER BY detection.recording_id, (version.state = 'Active') DESC, detection.detected_at DESC, detection.model_version DESC
        ) AS kept
        WHERE spare.recording_id = kept.recording_id
          AND spare.model_version <> kept.model_version
        """;

    private const string AddTheVersionWithoutAModel =
        """
        INSERT INTO segment_model_version (number, made_at)
        SELECT coalesce(greatest(
            (SELECT max(number) FROM segment_model_version),
            (SELECT max(candidate) FROM segment_learning_round),
            (SELECT max(in_use_version) FROM segment_learning_round),
            (SELECT max(model_version) FROM segment_detection),
            (SELECT max(model_version) FROM segment_skip_event),
            (SELECT max(chapters_model_version) FROM encode_job)), 0) + 1, now()
        """;

    private const string WeightsOfNothing = """{"classes":{"Break":{"bias":0,"features":{}}}}""";

    private const string ThresholdsOfNothing =
        """{"silenceDbfs":-55,"blackLevel":0.1,"sceneChange":0.3,"gridToleranceSec":1,"gridPenalty":-3,"lambda":1,"lambdaStation":10,"lambdaSeries":10}""";

    protected override void Up(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.Sql(TakeTheTables);
        migrationBuilder.Sql(KeepOneDetectionOfEachRecording);

        migrationBuilder.DropPrimaryKey(
            name: "pk_segment_detection",
            table: "segment_detection");

        migrationBuilder.AddPrimaryKey(
            name: "pk_segment_detection",
            table: "segment_detection",
            column: "recording_id");

        migrationBuilder.DropIndex(
            name: "ux_segment_model_version_active",
            table: "segment_model_version");

        migrationBuilder.DropCheckConstraint(
            name: "ck_segment_model_version_built_in",
            table: "segment_model_version");

        migrationBuilder.DropCheckConstraint(
            name: "ck_segment_model_version_by_hand",
            table: "segment_model_version");

        migrationBuilder.DropCheckConstraint(
            name: "ck_segment_model_version_evaluation",
            table: "segment_model_version");

        migrationBuilder.DropCheckConstraint(
            name: "ck_segment_model_version_kinds",
            table: "segment_model_version");

        migrationBuilder.DropCheckConstraint(
            name: "ck_segment_model_version_parameters",
            table: "segment_model_version");

        migrationBuilder.DropCheckConstraint(
            name: "ck_segment_model_version_rollback",
            table: "segment_model_version");

        migrationBuilder.DropCheckConstraint(
            name: "ck_segment_model_version_state",
            table: "segment_model_version");

        migrationBuilder.DropCheckConstraint(
            name: "ck_segment_model_version_times",
            table: "segment_model_version");

        migrationBuilder.RenameColumn(
            name: "trained_at",
            table: "segment_model_version",
            newName: "made_at");

        migrationBuilder.Sql("UPDATE segment_model_version SET made_at = adopted_at WHERE adopted_at IS NOT NULL");

        migrationBuilder.DropColumn(
            name: "adopted_at",
            table: "segment_model_version");

        migrationBuilder.DropColumn(
            name: "built_in",
            table: "segment_model_version");

        migrationBuilder.DropColumn(
            name: "by_hand",
            table: "segment_model_version");

        migrationBuilder.DropColumn(
            name: "chosen_by_hand_at",
            table: "segment_model_version");

        migrationBuilder.DropColumn(
            name: "evidence",
            table: "segment_model_version");

        migrationBuilder.DropColumn(
            name: "kinds",
            table: "segment_model_version");

        migrationBuilder.DropColumn(
            name: "metrics",
            table: "segment_model_version");

        migrationBuilder.DropColumn(
            name: "retired_at",
            table: "segment_model_version");

        migrationBuilder.DropColumn(
            name: "rollback",
            table: "segment_model_version");

        migrationBuilder.DropColumn(
            name: "rolled_back_at",
            table: "segment_model_version");

        migrationBuilder.DropColumn(
            name: "series_offsets",
            table: "segment_model_version");

        migrationBuilder.DropColumn(
            name: "standardisation",
            table: "segment_model_version");

        migrationBuilder.DropColumn(
            name: "state",
            table: "segment_model_version");

        migrationBuilder.DropColumn(
            name: "station_offsets",
            table: "segment_model_version");

        migrationBuilder.DropColumn(
            name: "stations",
            table: "segment_model_version");

        migrationBuilder.DropColumn(
            name: "thresholds",
            table: "segment_model_version");

        migrationBuilder.DropColumn(
            name: "weights",
            table: "segment_model_version");

        migrationBuilder.AddColumn<string>(
            name: "model",
            table: "segment_model_version",
            type: "jsonb",
            nullable: true);

        migrationBuilder.AddCheckConstraint(
            name: "ck_segment_model_version_model",
            table: "segment_model_version",
            sql: "jsonb_typeof(model) = 'object'");

        migrationBuilder.Sql(AddTheVersionWithoutAModel);
        migrationBuilder.Sql("UPDATE segment_detection SET model_version = (SELECT max(number) FROM segment_model_version)");
        migrationBuilder.Sql("DELETE FROM segment_learning_round");

        migrationBuilder.DropCheckConstraint(
            name: "ck_segment_learning_round_candidate_figures",
            table: "segment_learning_round");

        migrationBuilder.DropCheckConstraint(
            name: "ck_segment_learning_round_in_use_version",
            table: "segment_learning_round");

        migrationBuilder.DropCheckConstraint(
            name: "ck_segment_learning_round_judged",
            table: "segment_learning_round");

        migrationBuilder.DropCheckConstraint(
            name: "ck_segment_learning_round_outcome",
            table: "segment_learning_round");

        migrationBuilder.DropCheckConstraint(
            name: "ck_segment_learning_round_verdict",
            table: "segment_learning_round");

        migrationBuilder.DropColumn(
            name: "candidate",
            table: "segment_learning_round");

        migrationBuilder.DropColumn(
            name: "candidate_evidence",
            table: "segment_learning_round");

        migrationBuilder.DropColumn(
            name: "candidate_metrics",
            table: "segment_learning_round");

        migrationBuilder.DropColumn(
            name: "in_use_metrics",
            table: "segment_learning_round");

        migrationBuilder.DropColumn(
            name: "in_use_version",
            table: "segment_learning_round");

        migrationBuilder.DropColumn(
            name: "verdict",
            table: "segment_learning_round");

        migrationBuilder.AlterColumn<string>(
            name: "outcome",
            table: "segment_learning_round",
            type: "character varying(32)",
            maxLength: 32,
            nullable: false,
            oldClrType: typeof(string),
            oldType: "character varying(32)",
            oldMaxLength: 32,
            oldNullable: true);

        migrationBuilder.AddColumn<string>(
            name: "figures",
            table: "segment_learning_round",
            type: "jsonb",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "version",
            table: "segment_learning_round",
            type: "integer",
            nullable: true);

        migrationBuilder.AddCheckConstraint(
            name: "ck_segment_learning_round_figures",
            table: "segment_learning_round",
            sql: "jsonb_typeof(figures) = 'object'");

        migrationBuilder.AddCheckConstraint(
            name: "ck_segment_learning_round_outcome",
            table: "segment_learning_round",
            sql: "outcome IN ('NothingNew', 'NothingToLearnFrom', 'NotYet', 'Adopted', 'Unchanged', 'WentBack', 'Failed', 'Stopped') AND outcome <> 'Stopped'");

        migrationBuilder.AddCheckConstraint(
            name: "ck_segment_learning_round_version",
            table: "segment_learning_round",
            sql: "(version IS NOT NULL) = (outcome IN ('Adopted', 'WentBack')) AND (version IS NULL OR version >= 1)");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.Sql(TakeTheTables);
        migrationBuilder.Sql("DELETE FROM segment_learning_round");

        migrationBuilder.DropCheckConstraint(
            name: "ck_segment_learning_round_figures",
            table: "segment_learning_round");

        migrationBuilder.DropCheckConstraint(
            name: "ck_segment_learning_round_outcome",
            table: "segment_learning_round");

        migrationBuilder.DropCheckConstraint(
            name: "ck_segment_learning_round_version",
            table: "segment_learning_round");

        migrationBuilder.DropColumn(
            name: "figures",
            table: "segment_learning_round");

        migrationBuilder.DropColumn(
            name: "version",
            table: "segment_learning_round");

        migrationBuilder.AlterColumn<string>(
            name: "outcome",
            table: "segment_learning_round",
            type: "character varying(32)",
            maxLength: 32,
            nullable: true,
            oldClrType: typeof(string),
            oldType: "character varying(32)",
            oldMaxLength: 32);

        migrationBuilder.AddColumn<int>(
            name: "candidate",
            table: "segment_learning_round",
            type: "integer",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "candidate_evidence",
            table: "segment_learning_round",
            type: "jsonb",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "candidate_metrics",
            table: "segment_learning_round",
            type: "jsonb",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "in_use_metrics",
            table: "segment_learning_round",
            type: "jsonb",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "in_use_version",
            table: "segment_learning_round",
            type: "integer",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "verdict",
            table: "segment_learning_round",
            type: "character varying(32)",
            maxLength: 32,
            nullable: true);

        migrationBuilder.AddCheckConstraint(
            name: "ck_segment_learning_round_candidate_figures",
            table: "segment_learning_round",
            sql: "(candidate IS NOT NULL OR (candidate_metrics IS NULL AND candidate_evidence IS NULL))\nAND (candidate_metrics IS NULL OR jsonb_typeof(candidate_metrics) = 'object')\nAND (candidate_evidence IS NULL OR jsonb_typeof(candidate_evidence) = 'object')");

        migrationBuilder.AddCheckConstraint(
            name: "ck_segment_learning_round_in_use_version",
            table: "segment_learning_round",
            sql: "in_use_version >= 1");

        migrationBuilder.AddCheckConstraint(
            name: "ck_segment_learning_round_judged",
            table: "segment_learning_round",
            sql: "(candidate IS NOT NULL OR (verdict IS NULL AND in_use_metrics IS NULL AND in_use_version IS NULL)) AND (in_use_metrics IS NULL OR jsonb_typeof(in_use_metrics) = 'object')");

        migrationBuilder.AddCheckConstraint(
            name: "ck_segment_learning_round_outcome",
            table: "segment_learning_round",
            sql: "outcome IN ('NothingToLearnFrom', 'Kept', 'Adopted', 'Stopped', 'InUseChangedMeanwhile', 'NothingNew', 'HeldAfterRollback', 'Failed') AND outcome <> 'Stopped'");

        migrationBuilder.AddCheckConstraint(
            name: "ck_segment_learning_round_verdict",
            table: "segment_learning_round",
            sql: "verdict IN ('Adopted', 'ChosenByHand', 'TooLittleEvidence', 'NoBetterAtBoundaries', 'HeldAfterRollback', 'LosesOpeningsOrEndings')");

        migrationBuilder.DropCheckConstraint(
            name: "ck_segment_model_version_model",
            table: "segment_model_version");

        migrationBuilder.DropColumn(
            name: "model",
            table: "segment_model_version");

        migrationBuilder.RenameColumn(
            name: "made_at",
            table: "segment_model_version",
            newName: "trained_at");

        migrationBuilder.AddColumn<DateTime>(
            name: "adopted_at",
            table: "segment_model_version",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "built_in",
            table: "segment_model_version",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<bool>(
            name: "by_hand",
            table: "segment_model_version",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<DateTime>(
            name: "chosen_by_hand_at",
            table: "segment_model_version",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "evidence",
            table: "segment_model_version",
            type: "jsonb",
            nullable: true);

        migrationBuilder.AddColumn<short>(
            name: "kinds",
            table: "segment_model_version",
            type: "smallint",
            nullable: false,
            defaultValue: (short)2);

        migrationBuilder.AddColumn<string>(
            name: "metrics",
            table: "segment_model_version",
            type: "jsonb",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "retired_at",
            table: "segment_model_version",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "rollback",
            table: "segment_model_version",
            type: "jsonb",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "rolled_back_at",
            table: "segment_model_version",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "series_offsets",
            table: "segment_model_version",
            type: "jsonb",
            nullable: false,
            defaultValue: "{}");

        migrationBuilder.AddColumn<string>(
            name: "standardisation",
            table: "segment_model_version",
            type: "jsonb",
            nullable: false,
            defaultValue: "{}");

        migrationBuilder.AddColumn<string>(
            name: "state",
            table: "segment_model_version",
            type: "character varying(32)",
            maxLength: 32,
            nullable: false,
            defaultValue: "Candidate");

        migrationBuilder.AddColumn<string>(
            name: "station_offsets",
            table: "segment_model_version",
            type: "jsonb",
            nullable: false,
            defaultValue: "{}");

        migrationBuilder.AddColumn<string>(
            name: "stations",
            table: "segment_model_version",
            type: "jsonb",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "thresholds",
            table: "segment_model_version",
            type: "jsonb",
            nullable: false,
            defaultValue: ThresholdsOfNothing);

        migrationBuilder.AddColumn<string>(
            name: "weights",
            table: "segment_model_version",
            type: "jsonb",
            nullable: false,
            defaultValue: WeightsOfNothing);

        migrationBuilder.Sql(
            """
            ALTER TABLE segment_model_version
                ALTER COLUMN by_hand DROP DEFAULT,
                ALTER COLUMN kinds DROP DEFAULT,
                ALTER COLUMN series_offsets DROP DEFAULT,
                ALTER COLUMN standardisation DROP DEFAULT,
                ALTER COLUMN state DROP DEFAULT,
                ALTER COLUMN station_offsets DROP DEFAULT,
                ALTER COLUMN thresholds DROP DEFAULT,
                ALTER COLUMN weights DROP DEFAULT
            """);

        migrationBuilder.AddCheckConstraint(
            name: "ck_segment_model_version_built_in",
            table: "segment_model_version",
            sql: "NOT built_in OR evidence IS NULL");

        migrationBuilder.AddCheckConstraint(
            name: "ck_segment_model_version_by_hand",
            table: "segment_model_version",
            sql: "NOT by_hand OR (state = 'Active' AND chosen_by_hand_at IS NOT NULL)");

        migrationBuilder.AddCheckConstraint(
            name: "ck_segment_model_version_evaluation",
            table: "segment_model_version",
            sql: "(metrics IS NULL OR jsonb_typeof(metrics) = 'object')\nAND (stations IS NULL OR jsonb_typeof(stations) = 'array')\nAND (evidence IS NULL OR jsonb_typeof(evidence) = 'object')\nAND (rollback IS NULL OR jsonb_typeof(rollback) = 'object')");

        migrationBuilder.AddCheckConstraint(
            name: "ck_segment_model_version_kinds",
            table: "segment_model_version",
            sql: "kinds IN (2, 4)");

        migrationBuilder.AddCheckConstraint(
            name: "ck_segment_model_version_parameters",
            table: "segment_model_version",
            sql: "jsonb_typeof(weights) = 'object'\nAND jsonb_typeof(station_offsets) = 'object'\nAND jsonb_typeof(series_offsets) = 'object'\nAND jsonb_typeof(thresholds) = 'object'\nAND jsonb_typeof(standardisation) = 'object'");

        migrationBuilder.AddCheckConstraint(
            name: "ck_segment_model_version_rollback",
            table: "segment_model_version",
            sql: "(rolled_back_at IS NULL) = (rollback IS NULL) AND (rolled_back_at IS NULL OR state = 'Retired')");

        migrationBuilder.AddCheckConstraint(
            name: "ck_segment_model_version_state",
            table: "segment_model_version",
            sql: "state IN ('Candidate', 'Active', 'Retired')");

        migrationBuilder.AddCheckConstraint(
            name: "ck_segment_model_version_times",
            table: "segment_model_version",
            sql: "(adopted_at IS NULL) = (state = 'Candidate')\nAND (retired_at IS NOT NULL) = (state = 'Retired')\nAND (adopted_at IS NULL OR adopted_at >= trained_at)\nAND (retired_at IS NULL OR retired_at >= adopted_at)");

        migrationBuilder.CreateIndex(
            name: "ux_segment_model_version_active",
            table: "segment_model_version",
            column: "state",
            unique: true,
            filter: "state = 'Active'");

        migrationBuilder.DropPrimaryKey(
            name: "pk_segment_detection",
            table: "segment_detection");

        migrationBuilder.AddPrimaryKey(
            name: "pk_segment_detection",
            table: "segment_detection",
            columns: ["recording_id", "model_version"]);
    }
}
