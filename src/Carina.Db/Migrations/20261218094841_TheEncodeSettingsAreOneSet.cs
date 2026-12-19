using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Carina.Db.Migrations;

public partial class TheEncodeSettingsAreOneSet : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.AddColumn<string>(
            name: "codec",
            table: "encode_auto_run",
            type: "character varying(32)",
            maxLength: 32,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "deinterlace",
            table: "encode_auto_run",
            type: "character varying(32)",
            maxLength: 32,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "encoder",
            table: "encode_auto_run",
            type: "character varying(32)",
            maxLength: 32,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "output_root",
            table: "encode_auto_run",
            type: "character varying(64)",
            maxLength: 64,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "resolution",
            table: "encode_auto_run",
            type: "character varying(32)",
            maxLength: 32,
            nullable: true);

        migrationBuilder.AddCheckConstraint(
            name: "ck_encode_auto_run_codec",
            table: "encode_auto_run",
            sql: "codec IS NULL OR codec IN ('H264', 'H265')");

        migrationBuilder.AddCheckConstraint(
            name: "ck_encode_auto_run_deinterlace",
            table: "encode_auto_run",
            sql: "deinterlace IS NULL OR deinterlace IN ('Leave', 'EveryFrame', 'EveryField')");

        migrationBuilder.AddCheckConstraint(
            name: "ck_encode_auto_run_encoder",
            table: "encode_auto_run",
            sql: "encoder IS NULL OR encoder IN ('Auto', 'Software', 'Vaapi', 'Nvenc')");

        migrationBuilder.AddCheckConstraint(
            name: "ck_encode_auto_run_output_root",
            table: "encode_auto_run",
            sql: "output_root IS NULL OR (btrim(output_root) = output_root\nAND length(output_root) > 0\nAND output_root <> '.'\nAND strpos(output_root, '/') = 0\nAND strpos(output_root, chr(92)) = 0\nAND strpos(output_root, '..') = 0)");

        migrationBuilder.AddCheckConstraint(
            name: "ck_encode_auto_run_resolution",
            table: "encode_auto_run",
            sql: "resolution IS NULL OR resolution IN ('AsSource', 'FullHd', 'Hd')");

        migrationBuilder.Sql(
            """
            UPDATE encode_auto_run AS run
            SET codec = standing.codec,
                encoder = 'Auto',
                resolution = standing.resolution,
                deinterlace = standing.deinterlace,
                output_root = standing.output_root
            FROM (
                SELECT profile.codec, profile.resolution, profile.deinterlace, destination.output_root
                FROM encode_destination AS destination
                JOIN encode_profile AS profile ON profile.id = destination.default_profile_id
                WHERE destination.retired_at IS NULL
                ORDER BY destination.defined_at DESC, destination.id DESC
                LIMIT 1
            ) AS standing
            WHERE run.id = 1;
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.DropCheckConstraint(
            name: "ck_encode_auto_run_codec",
            table: "encode_auto_run");

        migrationBuilder.DropCheckConstraint(
            name: "ck_encode_auto_run_deinterlace",
            table: "encode_auto_run");

        migrationBuilder.DropCheckConstraint(
            name: "ck_encode_auto_run_encoder",
            table: "encode_auto_run");

        migrationBuilder.DropCheckConstraint(
            name: "ck_encode_auto_run_output_root",
            table: "encode_auto_run");

        migrationBuilder.DropCheckConstraint(
            name: "ck_encode_auto_run_resolution",
            table: "encode_auto_run");

        migrationBuilder.DropColumn(
            name: "codec",
            table: "encode_auto_run");

        migrationBuilder.DropColumn(
            name: "deinterlace",
            table: "encode_auto_run");

        migrationBuilder.DropColumn(
            name: "encoder",
            table: "encode_auto_run");

        migrationBuilder.DropColumn(
            name: "output_root",
            table: "encode_auto_run");

        migrationBuilder.DropColumn(
            name: "resolution",
            table: "encode_auto_run");
    }
}
