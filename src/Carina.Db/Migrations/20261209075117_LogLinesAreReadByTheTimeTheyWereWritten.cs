using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Carina.Db.Migrations;

public partial class LogLinesAreReadByTheTimeTheyWereWritten : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "ix_log_line_id_desc",
            table: "log_line");

        migrationBuilder.DropIndex(
            name: "ix_log_line_source_id_desc",
            table: "log_line");

        migrationBuilder.CreateIndex(
            name: "ix_log_line_written_at_id_desc",
            table: "log_line",
            columns: new[] { "written_at", "id" },
            descending: new bool[0]);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "ix_log_line_written_at_id_desc",
            table: "log_line");

        migrationBuilder.CreateIndex(
            name: "ix_log_line_id_desc",
            table: "log_line",
            column: "id",
            descending: new bool[0]);

        migrationBuilder.CreateIndex(
            name: "ix_log_line_source_id_desc",
            table: "log_line",
            columns: new[] { "source", "id" },
            descending: new[] { false, true });
    }
}
