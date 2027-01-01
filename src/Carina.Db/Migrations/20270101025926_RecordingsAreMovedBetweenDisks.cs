using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Carina.Db.Migrations
{
    public partial class RecordingsAreMovedBetweenDisks : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "recording_move",
                columns: table => new
                {
                    recording_id = table.Column<Guid>(type: "uuid", nullable: false),
                    from_disk = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    to_disk = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    step = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    reason = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    bytes = table.Column<long>(type: "bigint", nullable: true),
                    asked_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    changed_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_recording_move", x => x.recording_id);
                    table.CheckConstraint("ck_recording_move_disks", "to_disk <> from_disk");
                    table.CheckConstraint("ck_recording_move_step", "step IN ('waiting', 'copying', 'switched', 'done', 'failed')");
                    table.ForeignKey(
                        name: "fk_recording_move_recording_recording_id",
                        column: x => x.recording_id,
                        principalTable: "recording",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "recording_move");
        }
    }
}
