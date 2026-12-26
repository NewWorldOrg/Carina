using System;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Carina.Db.Migrations;

public partial class WordsAroundAdvertsAreKept : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.CreateTable(
            name: "segment_heard_words",
            columns: table => new
            {
                recording_id = table.Column<Guid>(type: "uuid", nullable: false),
                starts = table.Column<TimeSpan>(type: "interval", nullable: false),
                ends = table.Column<TimeSpan>(type: "interval", nullable: false),
                model = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                text = table.Column<string>(type: "text", nullable: false),
                heard_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_segment_heard_words", x => new { x.recording_id, x.starts, x.ends, x.model });
                table.CheckConstraint("ck_segment_heard_words_model", "model <> ''");
                table.CheckConstraint("ck_segment_heard_words_place", "starts >= interval '0' AND ends > starts");
            });

        migrationBuilder.CreateTable(
            name: "segment_hearing",
            columns: table => new
            {
                recording_id = table.Column<Guid>(type: "uuid", nullable: false),
                rules_version = table.Column<int>(type: "integer", nullable: false),
                model = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                words_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                finished_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                detected_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                failed_places = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_segment_hearing", x => x.recording_id);
                table.CheckConstraint("ck_segment_hearing_failed_places", "failed_places >= 0");
                table.CheckConstraint("ck_segment_hearing_model", "model <> ''");
                table.CheckConstraint("ck_segment_hearing_rules_version", "rules_version >= 1");
                table.CheckConstraint("ck_segment_hearing_words_at", "words_at <= finished_at");
            });
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.DropTable(
            name: "segment_heard_words");

        migrationBuilder.DropTable(
            name: "segment_hearing");
    }
}
