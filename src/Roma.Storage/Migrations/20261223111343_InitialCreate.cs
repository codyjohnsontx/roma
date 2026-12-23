using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Roma.Storage.Migrations;

/// <inheritdoc />
public partial class _20261223111343_InitialCreate : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "LocalDevice",
            columns: table => new
            {
                Key = table.Column<int>(type: "INTEGER", nullable: false),
                DeviceId = table.Column<Guid>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_LocalDevice", x => x.Key);
            });

        migrationBuilder.CreateTable(
            name: "OneOffItem",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                SectionId = table.Column<Guid>(type: "TEXT", nullable: false),
                Title = table.Column<string>(type: "TEXT", nullable: false),
                SortOrder = table.Column<int>(type: "INTEGER", nullable: false),
                Day = table.Column<DateOnly>(type: "TEXT", nullable: false),
                DoneOn = table.Column<DateOnly>(type: "TEXT", nullable: true),
                DeviceId = table.Column<Guid>(type: "TEXT", nullable: false),
                FieldClock = table.Column<string>(type: "TEXT", nullable: false),
                IsDeleted = table.Column<bool>(type: "INTEGER", nullable: false),
                ServerVersion = table.Column<long>(type: "INTEGER", nullable: true),
                TimerSetup_BreakMinutes = table.Column<int>(type: "INTEGER", nullable: true),
                TimerSetup_FocusMinutes = table.Column<int>(type: "INTEGER", nullable: true),
                TimerSetup_Kind = table.Column<string>(type: "TEXT", nullable: true),
                TimerSetup_Rounds = table.Column<int>(type: "INTEGER", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_OneOffItem", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "RoutineCheck",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                RoutineItemId = table.Column<Guid>(type: "TEXT", nullable: false),
                Day = table.Column<DateOnly>(type: "TEXT", nullable: false),
                IsDone = table.Column<bool>(type: "INTEGER", nullable: false),
                DoneAtUtc = table.Column<DateTime>(type: "TEXT", nullable: true),
                IsRemoved = table.Column<bool>(type: "INTEGER", nullable: false),
                DeviceId = table.Column<Guid>(type: "TEXT", nullable: false),
                FieldClock = table.Column<string>(type: "TEXT", nullable: false),
                IsDeleted = table.Column<bool>(type: "INTEGER", nullable: false),
                ServerVersion = table.Column<long>(type: "INTEGER", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_RoutineCheck", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "RoutineItem",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                SectionId = table.Column<Guid>(type: "TEXT", nullable: false),
                Title = table.Column<string>(type: "TEXT", nullable: false),
                SortOrder = table.Column<int>(type: "INTEGER", nullable: false),
                StartsOn = table.Column<DateOnly>(type: "TEXT", nullable: false),
                EndsOn = table.Column<DateOnly>(type: "TEXT", nullable: true),
                DeviceId = table.Column<Guid>(type: "TEXT", nullable: false),
                FieldClock = table.Column<string>(type: "TEXT", nullable: false),
                IsDeleted = table.Column<bool>(type: "INTEGER", nullable: false),
                ServerVersion = table.Column<long>(type: "INTEGER", nullable: true),
                TimerSetup_BreakMinutes = table.Column<int>(type: "INTEGER", nullable: true),
                TimerSetup_FocusMinutes = table.Column<int>(type: "INTEGER", nullable: true),
                TimerSetup_Kind = table.Column<string>(type: "TEXT", nullable: true),
                TimerSetup_Rounds = table.Column<int>(type: "INTEGER", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_RoutineItem", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "Section",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                Name = table.Column<string>(type: "TEXT", nullable: false),
                SortOrder = table.Column<int>(type: "INTEGER", nullable: false),
                DeviceId = table.Column<Guid>(type: "TEXT", nullable: false),
                FieldClock = table.Column<string>(type: "TEXT", nullable: false),
                IsDeleted = table.Column<bool>(type: "INTEGER", nullable: false),
                ServerVersion = table.Column<long>(type: "INTEGER", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Section", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "TimeEntry",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                ItemId = table.Column<Guid>(type: "TEXT", nullable: false),
                ItemKind = table.Column<string>(type: "TEXT", nullable: false),
                Day = table.Column<DateOnly>(type: "TEXT", nullable: false),
                StartedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                EndedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                Seconds = table.Column<int>(type: "INTEGER", nullable: false),
                DeviceId = table.Column<Guid>(type: "TEXT", nullable: false),
                Finished = table.Column<bool>(type: "INTEGER", nullable: false),
                FieldClock = table.Column<string>(type: "TEXT", nullable: false),
                IsDeleted = table.Column<bool>(type: "INTEGER", nullable: false),
                ServerVersion = table.Column<long>(type: "INTEGER", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_TimeEntry", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "TimerRun",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                ItemId = table.Column<Guid>(type: "TEXT", nullable: false),
                ItemKind = table.Column<string>(type: "TEXT", nullable: false),
                DeviceId = table.Column<Guid>(type: "TEXT", nullable: false),
                StartedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                PhaseIndex = table.Column<int>(type: "INTEGER", nullable: false),
                PhaseEndsAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                PausedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: true),
                PausedTotalSeconds = table.Column<int>(type: "INTEGER", nullable: false),
                State = table.Column<string>(type: "TEXT", nullable: false),
                FieldClock = table.Column<string>(type: "TEXT", nullable: false),
                IsDeleted = table.Column<bool>(type: "INTEGER", nullable: false),
                ServerVersion = table.Column<long>(type: "INTEGER", nullable: true),
                Setup_BreakMinutes = table.Column<int>(type: "INTEGER", nullable: false),
                Setup_FocusMinutes = table.Column<int>(type: "INTEGER", nullable: false),
                Setup_Kind = table.Column<string>(type: "TEXT", nullable: false),
                Setup_Rounds = table.Column<int>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_TimerRun", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_RoutineCheck_RoutineItemId_Day",
            table: "RoutineCheck",
            columns: new[] { "RoutineItemId", "Day" },
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "LocalDevice");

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
