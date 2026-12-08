using System;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Carina.Db.Migrations;

public partial class FailuresToMatchAndToEstimateAgainAreCountedAndTriedAgainLater : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateTime>(
            name: "matching_failed_at",
            table: "segment_extraction",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "matching_failures",
            table: "segment_extraction",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<DateTime>(
            name: "matching_retry_at",
            table: "segment_extraction",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "reestimation_failed_at",
            table: "segment_catalog_entry",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "reestimation_failed_version",
            table: "segment_catalog_entry",
            type: "integer",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "reestimation_failures",
            table: "segment_catalog_entry",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<DateTime>(
            name: "reestimation_retry_at",
            table: "segment_catalog_entry",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddCheckConstraint(
            name: "ck_segment_extraction_matching_failures",
            table: "segment_extraction",
            sql: "matching_failures >= 0\nAND (matching_failed_at IS NULL) = (matching_failures = 0)\nAND (matching_failed_at IS NULL OR matching_failed_at >= created_at)\nAND (matching_retry_at IS NULL) = (matching_failures = 0 OR matching_failures > 3)\nAND (matching_retry_at IS NULL OR matching_retry_at > matching_failed_at)");

        migrationBuilder.AddCheckConstraint(
            name: "ck_segment_catalog_entry_reestimation_failures",
            table: "segment_catalog_entry",
            sql: "reestimation_failures >= 0\nAND (reestimation_failed_at IS NULL) = (reestimation_failures = 0)\nAND (reestimation_failed_version IS NULL) = (reestimation_failures = 0)\nAND (reestimation_failed_version IS NULL OR reestimation_failed_version >= 1)\nAND (reestimation_retry_at IS NULL) = (reestimation_failures = 0 OR reestimation_failures > 3)\nAND (reestimation_retry_at IS NULL OR reestimation_retry_at > reestimation_failed_at)");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "ck_segment_extraction_matching_failures",
            table: "segment_extraction");

        migrationBuilder.DropCheckConstraint(
            name: "ck_segment_catalog_entry_reestimation_failures",
            table: "segment_catalog_entry");

        migrationBuilder.DropColumn(
            name: "matching_failed_at",
            table: "segment_extraction");

        migrationBuilder.DropColumn(
            name: "matching_failures",
            table: "segment_extraction");

        migrationBuilder.DropColumn(
            name: "matching_retry_at",
            table: "segment_extraction");

        migrationBuilder.DropColumn(
            name: "reestimation_failed_at",
            table: "segment_catalog_entry");

        migrationBuilder.DropColumn(
            name: "reestimation_failed_version",
            table: "segment_catalog_entry");

        migrationBuilder.DropColumn(
            name: "reestimation_failures",
            table: "segment_catalog_entry");

        migrationBuilder.DropColumn(
            name: "reestimation_retry_at",
            table: "segment_catalog_entry");
    }
}
