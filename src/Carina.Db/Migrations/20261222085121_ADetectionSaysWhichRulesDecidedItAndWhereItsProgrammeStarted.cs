using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Carina.Db.Migrations;

public partial class ADetectionSaysWhichRulesDecidedItAndWhereItsProgrammeStarted : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.AddColumn<TimeSpan>(
            name: "programme_from",
            table: "segment_detection",
            type: "interval",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "rules_version",
            table: "segment_detection",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddCheckConstraint(
            name: "ck_segment_detection_programme_from",
            table: "segment_detection",
            sql: "programme_from > interval '0'");

        migrationBuilder.AddCheckConstraint(
            name: "ck_segment_detection_rules_version",
            table: "segment_detection",
            sql: "rules_version >= 0");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.DropCheckConstraint(
            name: "ck_segment_detection_programme_from",
            table: "segment_detection");

        migrationBuilder.DropCheckConstraint(
            name: "ck_segment_detection_rules_version",
            table: "segment_detection");

        migrationBuilder.DropColumn(
            name: "programme_from",
            table: "segment_detection");

        migrationBuilder.DropColumn(
            name: "rules_version",
            table: "segment_detection");
    }
}
