using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Roma.Storage.Migrations;

/// <inheritdoc />
public partial class _20261224130148_Sync : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "FieldDevices",
            table: "TimerRun",
            type: "TEXT",
            nullable: false,
            defaultValue: "{}");

        migrationBuilder.AddColumn<string>(
            name: "SendState",
            table: "TimerRun",
            type: "TEXT",
            nullable: false,
            defaultValue: "Waiting");

        migrationBuilder.AddColumn<string>(
            name: "FieldDevices",
            table: "TimeEntry",
            type: "TEXT",
            nullable: false,
            defaultValue: "{}");

        migrationBuilder.AddColumn<string>(
            name: "SendState",
            table: "TimeEntry",
            type: "TEXT",
            nullable: false,
            defaultValue: "Waiting");

        migrationBuilder.AddColumn<string>(
            name: "FieldDevices",
            table: "Section",
            type: "TEXT",
            nullable: false,
            defaultValue: "{}");

        migrationBuilder.AddColumn<string>(
            name: "SendState",
            table: "Section",
            type: "TEXT",
            nullable: false,
            defaultValue: "Waiting");

        migrationBuilder.AddColumn<string>(
            name: "FieldDevices",
            table: "RoutineItem",
            type: "TEXT",
            nullable: false,
            defaultValue: "{}");

        migrationBuilder.AddColumn<string>(
            name: "SendState",
            table: "RoutineItem",
            type: "TEXT",
            nullable: false,
            defaultValue: "Waiting");

        migrationBuilder.AddColumn<string>(
            name: "FieldDevices",
            table: "RoutineCheck",
            type: "TEXT",
            nullable: false,
            defaultValue: "{}");

        migrationBuilder.AddColumn<string>(
            name: "SendState",
            table: "RoutineCheck",
            type: "TEXT",
            nullable: false,
            defaultValue: "Waiting");

        migrationBuilder.AddColumn<string>(
            name: "FieldDevices",
            table: "OneOffItem",
            type: "TEXT",
            nullable: false,
            defaultValue: "{}");

        migrationBuilder.AddColumn<string>(
            name: "SendState",
            table: "OneOffItem",
            type: "TEXT",
            nullable: false,
            defaultValue: "Waiting");

        migrationBuilder.CreateTable(
            name: "SyncAccount",
            columns: table => new
            {
                Key = table.Column<int>(type: "INTEGER", nullable: false),
                AccountId = table.Column<string>(type: "TEXT", nullable: false),
                Email = table.Column<string>(type: "TEXT", nullable: true),
                Since = table.Column<long>(type: "INTEGER", nullable: false),
                LastSyncedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SyncAccount", x => x.Key);
            });

        // Until now every change was made on this computer and none was sent.
        foreach (var table in new[] { "Section", "RoutineItem", "RoutineCheck", "OneOffItem", "TimerRun", "TimeEntry" })
        {
            migrationBuilder.Sql($"""
                UPDATE "{table}" SET "FieldDevices" =
                    (SELECT json_group_object(field.key, "{table}"."DeviceId") FROM json_each("{table}"."FieldClock") AS field);
                """);
        }
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "SyncAccount");

        migrationBuilder.DropColumn(
            name: "FieldDevices",
            table: "TimerRun");

        migrationBuilder.DropColumn(
            name: "SendState",
            table: "TimerRun");

        migrationBuilder.DropColumn(
            name: "FieldDevices",
            table: "TimeEntry");

        migrationBuilder.DropColumn(
            name: "SendState",
            table: "TimeEntry");

        migrationBuilder.DropColumn(
            name: "FieldDevices",
            table: "Section");

        migrationBuilder.DropColumn(
            name: "SendState",
            table: "Section");

        migrationBuilder.DropColumn(
            name: "FieldDevices",
            table: "RoutineItem");

        migrationBuilder.DropColumn(
            name: "SendState",
            table: "RoutineItem");

        migrationBuilder.DropColumn(
            name: "FieldDevices",
            table: "RoutineCheck");

        migrationBuilder.DropColumn(
            name: "SendState",
            table: "RoutineCheck");

        migrationBuilder.DropColumn(
            name: "FieldDevices",
            table: "OneOffItem");

        migrationBuilder.DropColumn(
            name: "SendState",
            table: "OneOffItem");
    }
}
