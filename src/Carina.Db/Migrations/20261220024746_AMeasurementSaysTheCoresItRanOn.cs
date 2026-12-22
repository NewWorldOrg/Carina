using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Carina.Db.Migrations;

public partial class AMeasurementSaysTheCoresItRanOn : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.AddColumn<int>(
            name: "cores",
            table: "encode_quality_measurement",
            type: "integer",
            nullable: true);

        migrationBuilder.AddCheckConstraint(
            name: "ck_encode_quality_measurement_cores",
            table: "encode_quality_measurement",
            sql: "cores IS NULL OR (cores >= 1 AND outcome = 'Measured')");

        migrationBuilder.CreateIndex(
            name: "ix_encode_job_completed_ended",
            table: "encode_job",
            column: "ended_at",
            filter: "status = 'Completed'");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.DropCheckConstraint(
            name: "ck_encode_quality_measurement_cores",
            table: "encode_quality_measurement");

        migrationBuilder.DropIndex(
            name: "ix_encode_job_completed_ended",
            table: "encode_job");

        migrationBuilder.DropColumn(
            name: "cores",
            table: "encode_quality_measurement");
    }
}
