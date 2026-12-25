using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Roma.Server.Migrations;

/// <inheritdoc />
public partial class _20261224120525_AddSync : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<long>(
            name: "LastServerVersion",
            table: "User",
            type: "bigint",
            nullable: false,
            defaultValue: 0L);

        migrationBuilder.AddColumn<string>(
            name: "FieldDevices",
            table: "TimerRun",
            type: "jsonb",
            nullable: false,
            defaultValue: "{}");

        migrationBuilder.AddColumn<string>(
            name: "FieldDevices",
            table: "TimeEntry",
            type: "jsonb",
            nullable: false,
            defaultValue: "{}");

        migrationBuilder.AddColumn<string>(
            name: "FieldDevices",
            table: "Section",
            type: "jsonb",
            nullable: false,
            defaultValue: "{}");

        migrationBuilder.AddColumn<string>(
            name: "FieldDevices",
            table: "RoutineItem",
            type: "jsonb",
            nullable: false,
            defaultValue: "{}");

        migrationBuilder.AddColumn<string>(
            name: "FieldDevices",
            table: "RoutineCheck",
            type: "jsonb",
            nullable: false,
            defaultValue: "{}");

        migrationBuilder.AddColumn<string>(
            name: "FieldDevices",
            table: "OneOffItem",
            type: "jsonb",
            nullable: false,
            defaultValue: "{}");

        migrationBuilder.CreateIndex(
            name: "IX_TimerRun_UserId_ServerVersion",
            table: "TimerRun",
            columns: new[] { "UserId", "ServerVersion" });

        migrationBuilder.CreateIndex(
            name: "IX_TimeEntry_UserId_ServerVersion",
            table: "TimeEntry",
            columns: new[] { "UserId", "ServerVersion" });

        migrationBuilder.CreateIndex(
            name: "IX_Section_UserId_ServerVersion",
            table: "Section",
            columns: new[] { "UserId", "ServerVersion" });

        migrationBuilder.CreateIndex(
            name: "IX_RoutineItem_UserId_ServerVersion",
            table: "RoutineItem",
            columns: new[] { "UserId", "ServerVersion" });

        migrationBuilder.CreateIndex(
            name: "IX_RoutineCheck_UserId_ServerVersion",
            table: "RoutineCheck",
            columns: new[] { "UserId", "ServerVersion" });

        migrationBuilder.CreateIndex(
            name: "IX_OneOffItem_UserId_ServerVersion",
            table: "OneOffItem",
            columns: new[] { "UserId", "ServerVersion" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_TimerRun_UserId_ServerVersion",
            table: "TimerRun");

        migrationBuilder.DropIndex(
            name: "IX_TimeEntry_UserId_ServerVersion",
            table: "TimeEntry");

        migrationBuilder.DropIndex(
            name: "IX_Section_UserId_ServerVersion",
            table: "Section");

        migrationBuilder.DropIndex(
            name: "IX_RoutineItem_UserId_ServerVersion",
            table: "RoutineItem");

        migrationBuilder.DropIndex(
            name: "IX_RoutineCheck_UserId_ServerVersion",
            table: "RoutineCheck");

        migrationBuilder.DropIndex(
            name: "IX_OneOffItem_UserId_ServerVersion",
            table: "OneOffItem");

        migrationBuilder.DropColumn(
            name: "LastServerVersion",
            table: "User");

        migrationBuilder.DropColumn(
            name: "FieldDevices",
            table: "TimerRun");

        migrationBuilder.DropColumn(
            name: "FieldDevices",
            table: "TimeEntry");

        migrationBuilder.DropColumn(
            name: "FieldDevices",
            table: "Section");

        migrationBuilder.DropColumn(
            name: "FieldDevices",
            table: "RoutineItem");

        migrationBuilder.DropColumn(
            name: "FieldDevices",
            table: "RoutineCheck");

        migrationBuilder.DropColumn(
            name: "FieldDevices",
            table: "OneOffItem");
    }
}
