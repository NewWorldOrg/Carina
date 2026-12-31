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

    private const string TheDiskIsNamed = ", 'StorageUnavailable', 'FixedDiskNotUsed'";

    private const string TheDiskIsNamedAsJson = ", \"StorageUnavailable\", \"FixedDiskNotUsed\"";

    protected override void Up(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        Forget(migrationBuilder);
        Reasons(migrationBuilder, TheWriteFailed, TheDiskIsNamed, TheDiskIsNamedAsJson);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        Forget(migrationBuilder);

        migrationBuilder.Sql(
            """
            UPDATE recording
            SET interruptions = (
                SELECT jsonb_agg(
                    CASE WHEN held.entry ->> 'fault' = 'StorageUnavailable'
                         THEN jsonb_set(held.entry, '{fault}', '"DriverLost"'::jsonb)
                         ELSE held.entry END
                    ORDER BY held.position)
                FROM jsonb_array_elements(interruptions) WITH ORDINALITY AS held(entry, position))
            WHERE interruptions @> '[{"fault": "StorageUnavailable"}]'::jsonb;

            UPDATE recording
            SET outcome_detail = COALESCE((
                SELECT jsonb_agg(
                    CASE WHEN held.entry ->> 'fault' = 'StorageUnavailable'
                         THEN jsonb_set(held.entry, '{fault}', '"DriverLost"'::jsonb)
                         ELSE held.entry END
                    ORDER BY held.position)
                FROM jsonb_array_elements(outcome_detail) WITH ORDINALITY AS held(entry, position)
                WHERE held.entry ->> 'fault' IS DISTINCT FROM 'FixedDiskNotUsed'), '[]'::jsonb)
            WHERE outcome_detail @> '[{"fault": "StorageUnavailable"}]'::jsonb
               OR outcome_detail @> '[{"fault": "FixedDiskNotUsed"}]'::jsonb;

            UPDATE reservation_outcome
            SET faults = COALESCE((
                SELECT jsonb_agg(named.fault ORDER BY named.first_position)
                FROM (
                    SELECT CASE WHEN held.fault = 'StorageUnavailable' THEN 'DriverLost' ELSE held.fault END AS fault,
                           min(held.position) AS first_position
                    FROM jsonb_array_elements_text(faults) WITH ORDINALITY AS held(fault, position)
                    WHERE held.fault <> 'FixedDiskNotUsed'
                    GROUP BY 1) AS named), '[]'::jsonb)
            WHERE faults ?| ARRAY['StorageUnavailable', 'FixedDiskNotUsed'];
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
