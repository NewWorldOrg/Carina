using System;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Carina.Db.Migrations;

public partial class TheDataBroadcastSwitchesAreKeptWithTheSettings : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "allows_communication",
            table: "data_broadcast_settings",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<bool>(
            name: "allows_hybridcast",
            table: "data_broadcast_settings",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<bool>(
            name: "hands_the_receiver_id",
            table: "data_broadcast_settings",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<bool>(
            name: "opens_automatically",
            table: "data_broadcast_settings",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<bool>(
            name: "plays_sounds",
            table: "data_broadcast_settings",
            type: "boolean",
            nullable: false,
            defaultValue: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "switches_changed_at",
            table: "data_broadcast_settings",
            type: "timestamp with time zone",
            nullable: true);
    }
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "allows_communication",
            table: "data_broadcast_settings");

        migrationBuilder.DropColumn(
            name: "allows_hybridcast",
            table: "data_broadcast_settings");

        migrationBuilder.DropColumn(
            name: "hands_the_receiver_id",
            table: "data_broadcast_settings");

        migrationBuilder.DropColumn(
            name: "opens_automatically",
            table: "data_broadcast_settings");

        migrationBuilder.DropColumn(
            name: "plays_sounds",
            table: "data_broadcast_settings");

        migrationBuilder.DropColumn(
            name: "switches_changed_at",
            table: "data_broadcast_settings");
    }
}
