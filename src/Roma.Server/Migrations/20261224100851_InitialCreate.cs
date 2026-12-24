using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Roma.Server.Migrations;

/// <inheritdoc />
public partial class _20261224100851_InitialCreate : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "OneOffItem",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                UserId = table.Column<Guid>(type: "uuid", nullable: false),
                SectionId = table.Column<Guid>(type: "uuid", nullable: false),
                Title = table.Column<string>(type: "text", nullable: false),
                SortOrder = table.Column<int>(type: "integer", nullable: false),
                Day = table.Column<DateOnly>(type: "date", nullable: false),
                DoneOn = table.Column<DateOnly>(type: "date", nullable: true),
                DeviceId = table.Column<Guid>(type: "uuid", nullable: false),
                FieldClock = table.Column<string>(type: "jsonb", nullable: false),
                IsDeleted = table.Column<bool>(type: "boolean", nullable: false),
                ServerVersion = table.Column<long>(type: "bigint", nullable: false),
                TimerSetup_BreakMinutes = table.Column<int>(type: "integer", nullable: true),
                TimerSetup_FocusMinutes = table.Column<int>(type: "integer", nullable: true),
                TimerSetup_Kind = table.Column<string>(type: "text", nullable: true),
                TimerSetup_Rounds = table.Column<int>(type: "integer", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_OneOffItem", x => new { x.UserId, x.Id });
            });

        migrationBuilder.CreateTable(
            name: "RoutineCheck",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                UserId = table.Column<Guid>(type: "uuid", nullable: false),
                RoutineItemId = table.Column<Guid>(type: "uuid", nullable: false),
                Day = table.Column<DateOnly>(type: "date", nullable: false),
                IsDone = table.Column<bool>(type: "boolean", nullable: false),
                DoneAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                IsRemoved = table.Column<bool>(type: "boolean", nullable: false),
                DeviceId = table.Column<Guid>(type: "uuid", nullable: false),
                FieldClock = table.Column<string>(type: "jsonb", nullable: false),
                IsDeleted = table.Column<bool>(type: "boolean", nullable: false),
                ServerVersion = table.Column<long>(type: "bigint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_RoutineCheck", x => new { x.UserId, x.Id });
            });

        migrationBuilder.CreateTable(
            name: "RoutineItem",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                UserId = table.Column<Guid>(type: "uuid", nullable: false),
                SectionId = table.Column<Guid>(type: "uuid", nullable: false),
                Title = table.Column<string>(type: "text", nullable: false),
                SortOrder = table.Column<int>(type: "integer", nullable: false),
                StartsOn = table.Column<DateOnly>(type: "date", nullable: false),
                EndsOn = table.Column<DateOnly>(type: "date", nullable: true),
                DeviceId = table.Column<Guid>(type: "uuid", nullable: false),
                FieldClock = table.Column<string>(type: "jsonb", nullable: false),
                IsDeleted = table.Column<bool>(type: "boolean", nullable: false),
                ServerVersion = table.Column<long>(type: "bigint", nullable: false),
                TimerSetup_BreakMinutes = table.Column<int>(type: "integer", nullable: true),
                TimerSetup_FocusMinutes = table.Column<int>(type: "integer", nullable: true),
                TimerSetup_Kind = table.Column<string>(type: "text", nullable: true),
                TimerSetup_Rounds = table.Column<int>(type: "integer", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_RoutineItem", x => new { x.UserId, x.Id });
            });

        migrationBuilder.CreateTable(
            name: "Section",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                UserId = table.Column<Guid>(type: "uuid", nullable: false),
                Name = table.Column<string>(type: "text", nullable: false),
                SortOrder = table.Column<int>(type: "integer", nullable: false),
                DeviceId = table.Column<Guid>(type: "uuid", nullable: false),
                FieldClock = table.Column<string>(type: "jsonb", nullable: false),
                IsDeleted = table.Column<bool>(type: "boolean", nullable: false),
                ServerVersion = table.Column<long>(type: "bigint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Section", x => new { x.UserId, x.Id });
            });

        migrationBuilder.CreateTable(
            name: "TimeEntry",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                UserId = table.Column<Guid>(type: "uuid", nullable: false),
                ItemId = table.Column<Guid>(type: "uuid", nullable: false),
                ItemKind = table.Column<string>(type: "text", nullable: false),
                Day = table.Column<DateOnly>(type: "date", nullable: false),
                StartedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                EndedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                Seconds = table.Column<int>(type: "integer", nullable: false),
                DeviceId = table.Column<Guid>(type: "uuid", nullable: false),
                Finished = table.Column<bool>(type: "boolean", nullable: false),
                FieldClock = table.Column<string>(type: "jsonb", nullable: false),
                IsDeleted = table.Column<bool>(type: "boolean", nullable: false),
                ServerVersion = table.Column<long>(type: "bigint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_TimeEntry", x => new { x.UserId, x.Id });
            });

        migrationBuilder.CreateTable(
            name: "TimerRun",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                UserId = table.Column<Guid>(type: "uuid", nullable: false),
                ItemId = table.Column<Guid>(type: "uuid", nullable: false),
                ItemKind = table.Column<string>(type: "text", nullable: false),
                DeviceId = table.Column<Guid>(type: "uuid", nullable: false),
                StartedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                PhaseIndex = table.Column<int>(type: "integer", nullable: false),
                PhaseEndsAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                PausedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                PausedTotalSeconds = table.Column<int>(type: "integer", nullable: false),
                State = table.Column<string>(type: "text", nullable: false),
                FieldClock = table.Column<string>(type: "jsonb", nullable: false),
                IsDeleted = table.Column<bool>(type: "boolean", nullable: false),
                ServerVersion = table.Column<long>(type: "bigint", nullable: false),
                Setup_BreakMinutes = table.Column<int>(type: "integer", nullable: false),
                Setup_FocusMinutes = table.Column<int>(type: "integer", nullable: false),
                Setup_Kind = table.Column<string>(type: "text", nullable: false),
                Setup_Rounds = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_TimerRun", x => new { x.UserId, x.Id });
            });

        migrationBuilder.CreateIndex(
            name: "IX_RoutineCheck_UserId_RoutineItemId_Day",
            table: "RoutineCheck",
            columns: new[] { "UserId", "RoutineItemId", "Day" },
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "OneOffItem");

        migrationBuilder.DropTable(
            name: "RoutineCheck");

        migrationBuilder.DropTable(
            name: "RoutineItem");

        migrationBuilder.DropTable(
            name: "Section");

        migrationBuilder.DropTable(
            name: "TimeEntry");

        migrationBuilder.DropTable(
            name: "TimerRun");
    }
}
