using System;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Carina.Db.Migrations;

public partial class TheSponsorLettersSeenAreKept : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "segment_sighting",
            columns: table => new
            {
                recording_id = table.Column<Guid>(type: "uuid", nullable: false),
                rules_version = table.Column<int>(type: "integer", nullable: false),
                reader_version = table.Column<int>(type: "integer", nullable: false),
                letters_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                finished_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                detected_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                failed_places = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_segment_sighting", x => x.recording_id);
                table.CheckConstraint("ck_segment_sighting_failed_places", "failed_places >= 0");
                table.CheckConstraint("ck_segment_sighting_letters_at", "letters_at <= finished_at");
                table.CheckConstraint("ck_segment_sighting_reader_version", "reader_version >= 1");
                table.CheckConstraint("ck_segment_sighting_rules_version", "rules_version >= 1");
            });

        migrationBuilder.CreateTable(
            name: "segment_sponsor_sighting",
            columns: table => new
            {
                recording_id = table.Column<Guid>(type: "uuid", nullable: false),
                starts = table.Column<TimeSpan>(type: "interval", nullable: false),
                ends = table.Column<TimeSpan>(type: "interval", nullable: false),
                reader_version = table.Column<int>(type: "integer", nullable: false),
                shows_sponsors = table.Column<bool>(type: "boolean", nullable: false),
                seen_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_segment_sponsor_sighting", x => new { x.recording_id, x.starts, x.ends, x.reader_version });
                table.CheckConstraint("ck_segment_sponsor_sighting_place", "starts >= interval '0' AND ends > starts");
                table.CheckConstraint("ck_segment_sponsor_sighting_reader_version", "reader_version >= 1");
            });
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "segment_sighting");

        migrationBuilder.DropTable(
            name: "segment_sponsor_sighting");
    }
}
