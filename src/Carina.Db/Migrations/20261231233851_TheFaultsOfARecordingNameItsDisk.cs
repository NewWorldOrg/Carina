using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Carina.Db.Migrations;

public partial class TheFaultsOfARecordingNameItsDisk : Migration
{
    private const string Breaking =
        "'TuneFailed', 'RefusedByDiskPrecheck', 'DiskExhausted', 'DriverLost', 'DrainGraceExpired', "
        + "'StoppedByHand', 'TunerContended', 'ScramblingUnresolved', 'LeftRunningUnwatched', 'DriverReplaced'";

    private const string Faults =
        "'TuneFailed', 'RefusedByDiskPrecheck', 'DiskExhausted', 'DriverLost', 'DrainGraceExpired', "
        + "'StoppedByHand', 'TunerContended', 'ScramblingUnresolved', 'ShortOfTheWindow', 'NothingLanded', "
        + "'SizeUnobserved', 'StoppedUnasked', 'LighterThanTheStream', 'HeavierThanTheStream', "
        + "'EndStillUndecided', 'LeftRunningUnwatched', 'DriverReplaced'";

    private const string FaultsAsJson =
        "\"TuneFailed\", \"RefusedByDiskPrecheck\", \"DiskExhausted\", \"DriverLost\", \"DrainGraceExpired\", "
        + "\"StoppedByHand\", \"TunerContended\", \"ScramblingUnresolved\", \"ShortOfTheWindow\", \"NothingLanded\", "
        + "\"SizeUnobserved\", \"StoppedUnasked\", \"LighterThanTheStream\", \"HeavierThanTheStream\", "
        + "\"EndStillUndecided\", \"LeftRunningUnwatched\", \"DriverReplaced\"";

    private const string TheWriteFailed = ", 'StorageUnavailable'";

    private const string NotConfirmedByThePrecheck = "'UnconfirmedByDiskPrecheck'";

    private const string TheBreaksNamed = TheWriteFailed + ", " + NotConfirmedByThePrecheck;

    private const string OffTheFixedDisk =
        "'FixedDiskNotFound', 'FixedDiskUnmeasured', 'FixedDiskNotWritable', 'FixedDiskShortOfRoom', "
        + "'FixedDiskStartUnanswered'";

    private const string TheDiskIsNamed = ", 'StorageUnavailable', " + OffTheFixedDisk + ", " + NotConfirmedByThePrecheck;

    private const string TheDiskIsNamedAsJson =
        ", \"StorageUnavailable\", \"FixedDiskNotFound\", \"FixedDiskUnmeasured\", \"FixedDiskNotWritable\", "
        + "\"FixedDiskShortOfRoom\", \"FixedDiskStartUnanswered\", \"UnconfirmedByDiskPrecheck\"";

    protected override void Up(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        Forget(migrationBuilder);
        Reasons(migrationBuilder, TheBreaksNamed, TheDiskIsNamed, TheDiskIsNamedAsJson);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        Forget(migrationBuilder);

        migrationBuilder.Sql(
            $$"""
            UPDATE recording
            SET interruptions = (
                SELECT jsonb_agg(
                    CASE held.entry ->> 'fault'
                         WHEN 'StorageUnavailable' THEN jsonb_set(held.entry, '{fault}', '"DriverLost"'::jsonb)
                         WHEN {{NotConfirmedByThePrecheck}}
                         THEN jsonb_set(held.entry, '{fault}', '"RefusedByDiskPrecheck"'::jsonb)
                         ELSE held.entry END
                    ORDER BY held.position)
                FROM jsonb_array_elements(interruptions) WITH ORDINALITY AS held(entry, position))
            WHERE interruptions @> '[{"fault": "StorageUnavailable"}]'::jsonb
               OR interruptions @> '[{"fault": "UnconfirmedByDiskPrecheck"}]'::jsonb;

            UPDATE recording
            SET outcome_detail = COALESCE(
                (
                    SELECT jsonb_agg(
                        CASE held.entry ->> 'fault'
                             WHEN 'StorageUnavailable'
                             THEN jsonb_set(
                                 held.entry,
                                 '{fault}',
                                 CASE WHEN recording.tuner_device_id IS NULL
                                      THEN '"StoppedUnasked"'::jsonb
                                      ELSE '"DriverLost"'::jsonb END)
                             WHEN {{NotConfirmedByThePrecheck}}
                             THEN jsonb_set(held.entry, '{fault}', '"RefusedByDiskPrecheck"'::jsonb)
                             ELSE held.entry END
                        ORDER BY held.position)
                    FROM jsonb_array_elements(recording.outcome_detail) WITH ORDINALITY AS held(entry, position)
                    WHERE held.entry ->> 'fault' <> ALL (ARRAY[{{OffTheFixedDisk}}])),
                CASE WHEN recording.recording_outcome IS NULL OR recording.recording_outcome = 'Complete'
                     THEN '[]'::jsonb
                     ELSE (
                         SELECT jsonb_build_array(jsonb_set(held.entry, '{fault}', '"RefusedByDiskPrecheck"'::jsonb))
                         FROM jsonb_array_elements(recording.outcome_detail) WITH ORDINALITY AS held(entry, position)
                         ORDER BY held.position
                         LIMIT 1)
                END)
            WHERE recording_reasons_name_any(
                outcome_detail,
                ARRAY['StorageUnavailable', {{OffTheFixedDisk}}, {{NotConfirmedByThePrecheck}}]);

            UPDATE reservation_outcome
            SET faults = COALESCE((
                SELECT jsonb_agg(named.fault ORDER BY named.first_position)
                FROM (
                    SELECT CASE held.fault
                                WHEN 'StorageUnavailable' THEN 'DriverLost'
                                WHEN {{NotConfirmedByThePrecheck}} THEN 'RefusedByDiskPrecheck'
                                ELSE held.fault END AS fault,
                           min(held.position) AS first_position
                    FROM jsonb_array_elements_text(faults) WITH ORDINALITY AS held(fault, position)
                    WHERE held.fault <> ALL (ARRAY[{{OffTheFixedDisk}}])
                    GROUP BY 1) AS named), '[]'::jsonb)
            WHERE faults ?| ARRAY['StorageUnavailable', {{OffTheFixedDisk}}, {{NotConfirmedByThePrecheck}}];
            """);

        Reasons(migrationBuilder, string.Empty, string.Empty, string.Empty);
    }

    private static void Forget(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "ck_reservation_outcome_faults",
            table: "reservation_outcome");

        migrationBuilder.DropCheckConstraint(
            name: "ck_recording_history",
            table: "recording");

        migrationBuilder.DropCheckConstraint(
            name: "ck_recording_reasons",
            table: "recording");
    }

    private static void Reasons(MigrationBuilder migrationBuilder, string breaking, string added, string addedAsJson)
    {
        migrationBuilder.AddCheckConstraint(
            name: "ck_reservation_outcome_faults",
            table: "reservation_outcome",
            sql: $"faults <@ '[{FaultsAsJson}{addedAsJson}]'::jsonb\n"
                 + "AND (kind <> 'TuneFailure' OR faults @> '[\"TuneFailed\"]'::jsonb)");

        migrationBuilder.AddCheckConstraint(
            name: "ck_recording_history",
            table: "recording",
            sql: $"recording_history_holds(interruptions, resume_count, ARRAY[{Breaking}{breaking}]::text[], "
                 + "started_at_actual)");

        migrationBuilder.AddCheckConstraint(
            name: "ck_recording_reasons",
            table: "recording",
            sql: $"recording_reasons_hold(outcome_detail, ARRAY[{Faults}{added}]::text[], "
                 + "ARRAY['NoLock', 'NoData', 'IncompletePsi', 'StreamMismatch']::text[], started_at_actual)");
    }
}
