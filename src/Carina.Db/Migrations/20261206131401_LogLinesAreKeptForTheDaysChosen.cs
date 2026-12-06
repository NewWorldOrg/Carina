using System;

using Microsoft.EntityFrameworkCore.Migrations;

using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Carina.Db.Migrations;

public partial class LogLinesAreKeptForTheDaysChosen : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "log_line",
            columns: table => new
            {
                id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                written_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                source = table.Column<string>(type: "text", nullable: false),
                level = table.Column<string>(type: "text", nullable: false),
                category = table.Column<string>(type: "text", nullable: false),
                message = table.Column<string>(type: "text", nullable: false),
                exception = table.Column<string>(type: "text", nullable: true),
                subjects = table.Column<string>(type: "jsonb", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_log_line", x => x.id);
                table.CheckConstraint("ck_log_line_level", "level IN ('Information', 'Warning', 'Error', 'Critical')");
                table.CheckConstraint("ck_log_line_source", "source IN ('Api', 'Driver')");
            });

        migrationBuilder.CreateTable(
            name: "log_settings",
            columns: table => new
            {
                id = table.Column<int>(type: "integer", nullable: false, defaultValue: 1),
                retention_days = table.Column<int>(type: "integer", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_log_settings", x => x.id);
                table.CheckConstraint("ck_log_settings_retention_days", "retention_days IS NULL OR retention_days IN (7, 30, 90, 180, 365)");
                table.CheckConstraint("ck_log_settings_single_row", "id = 1");
            });

        migrationBuilder.CreateIndex(
            name: "ix_log_line_id_desc",
            table: "log_line",
            column: "id",
            descending: new bool[0]);

        migrationBuilder.CreateIndex(
            name: "ix_log_line_level_id_desc",
            table: "log_line",
            columns: new[] { "level", "id" },
            descending: new[] { false, true });

        migrationBuilder.CreateIndex(
            name: "ix_log_line_source_id_desc",
            table: "log_line",
            columns: new[] { "source", "id" },
            descending: new[] { false, true });

        migrationBuilder.CreateIndex(
            name: "ix_log_line_subjects",
            table: "log_line",
            column: "subjects")
            .Annotation("Npgsql:IndexMethod", "gin");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "log_line");

        migrationBuilder.DropTable(
            name: "log_settings");
    }
}
