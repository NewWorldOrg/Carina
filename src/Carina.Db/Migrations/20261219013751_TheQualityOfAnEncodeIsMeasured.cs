using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Carina.Db.Migrations;

public partial class TheQualityOfAnEncodeIsMeasured : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.CreateTable(
            name: "encode_quality_measurement",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                measured_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                ffmpeg_version = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                revision = table.Column<int>(type: "integer", nullable: false),
                encoder = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                codec = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                resolution = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                deinterlace = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                outcome = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                reason = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                quantiser = table.Column<int>(type: "integer", nullable: true),
                first_delta = table.Column<double>(type: "double precision", nullable: true),
                second_delta = table.Column<double>(type: "double precision", nullable: true),
                size_ratio = table.Column<double>(type: "double precision", nullable: true),
                seconds_per_minute = table.Column<double>(type: "double precision", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_encode_quality_measurement", x => x.id);
                table.CheckConstraint("ck_encode_quality_measurement_ffmpeg_version", "btrim(ffmpeg_version) = ffmpeg_version AND length(ffmpeg_version) > 0");
                table.CheckConstraint("ck_encode_quality_measurement_reason", "(outcome = 'Failed'\n    AND reason IS NOT NULL\n    AND reason IN ('ProgrammeFailed', 'NothingMade', 'NoReading', 'NoWorkPlace'))\nOR (outcome = 'Measured'\n    AND (reason IS NULL OR reason = 'BelowTheBaseline'))\nOR (outcome NOT IN ('Failed', 'Measured')\n    AND reason IS NULL)");
                table.CheckConstraint("ck_encode_quality_measurement_result", "(outcome = 'Measured'\n    AND quantiser IS NOT NULL\n    AND quantiser BETWEEN 18 AND 34\n    AND first_delta IS NOT NULL\n    AND second_delta IS NOT NULL\n    AND size_ratio IS NOT NULL\n    AND size_ratio > 0\n    AND seconds_per_minute IS NOT NULL\n    AND seconds_per_minute >= 0)\nOR (outcome <> 'Measured'\n    AND quantiser IS NULL\n    AND first_delta IS NULL\n    AND second_delta IS NULL\n    AND size_ratio IS NULL\n    AND seconds_per_minute IS NULL)");
                table.CheckConstraint("ck_encode_quality_measurement_revision", "revision >= 1");
                table.CheckConstraint("ck_encode_quality_measurement_vocabulary", "outcome IN ('Asked', 'Measured', 'Failed', 'NoSample')\nAND encoder IN ('Software', 'Vaapi', 'Nvenc')\nAND codec IN ('H264', 'H265')\nAND resolution IN ('AsSource', 'FullHd', 'Hd')\nAND deinterlace IN ('Leave', 'EveryFrame', 'EveryField')");
            });

        migrationBuilder.CreateIndex(
            name: "ix_encode_quality_measurement_case",
            table: "encode_quality_measurement",
            columns: new[] { "ffmpeg_version", "revision", "encoder", "codec", "resolution", "deinterlace", "measured_at" });
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.DropTable(
            name: "encode_quality_measurement");
    }
}
