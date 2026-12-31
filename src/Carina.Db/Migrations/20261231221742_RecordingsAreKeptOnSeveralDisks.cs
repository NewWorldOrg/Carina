using System;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Carina.Db.Migrations;

public partial class RecordingsAreKeptOnSeveralDisks : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "recording_disk",
            columns: table => new
            {
                name = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                folder = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                in_use = table.Column<bool>(type: "boolean", nullable: false),
                @fixed = table.Column<bool>(name: "fixed", type: "boolean", nullable: false, defaultValue: false),
                changed_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_recording_disk", x => x.name);
                table.CheckConstraint("ck_recording_disk_fixed", "NOT fixed OR in_use");
                table.CheckConstraint("ck_recording_disk_name", "btrim(name) = name\nAND length(name) > 0\nAND name <> '.'\nAND strpos(name, '/') = 0\nAND strpos(name, chr(92)) = 0\nAND strpos(name, '..') = 0");
            });

        migrationBuilder.CreateIndex(
            name: "ux_recording_disk_fixed",
            table: "recording_disk",
            column: "fixed",
            unique: true,
            filter: "fixed");

        migrationBuilder.CreateIndex(
            name: "ux_recording_disk_folder",
            table: "recording_disk",
            column: "folder",
            unique: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "recording_disk");
    }
}
