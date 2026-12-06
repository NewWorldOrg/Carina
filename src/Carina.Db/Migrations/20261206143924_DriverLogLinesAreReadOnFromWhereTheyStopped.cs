using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Carina.Db.Migrations;

public partial class DriverLogLinesAreReadOnFromWhereTheyStopped : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "driver_boot_id",
            table: "log_settings",
            type: "text",
            nullable: true);

        migrationBuilder.AddColumn<long>(
            name: "driver_seq",
            table: "log_settings",
            type: "bigint",
            nullable: false,
            defaultValue: 0L);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "driver_boot_id",
            table: "log_settings");

        migrationBuilder.DropColumn(
            name: "driver_seq",
            table: "log_settings");
    }
}
