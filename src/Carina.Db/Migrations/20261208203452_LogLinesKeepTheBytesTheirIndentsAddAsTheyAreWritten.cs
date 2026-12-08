using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Carina.Db.Migrations;

public partial class LogLinesKeepTheBytesTheirIndentsAddAsTheyAreWritten : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<long>(
            name: "indent_bytes",
            table: "log_line",
            type: "bigint",
            nullable: false,
            computedColumnSql: "4 * (length(replace(message, chr(13) || chr(10), chr(10))) - length(translate(replace(message, chr(13) || chr(10), chr(10)), chr(10) || chr(13) || chr(12) || chr(133) || chr(8232) || chr(8233), ''))) + CASE WHEN exception IS NULL THEN 0 ELSE 4 * ((length(replace(exception, chr(13) || chr(10), chr(10))) - length(translate(replace(exception, chr(13) || chr(10), chr(10)), chr(10) || chr(13) || chr(12) || chr(133) || chr(8232) || chr(8233), ''))) + 1) + 1 END",
            stored: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "indent_bytes",
            table: "log_line");
    }
}
