using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Roma.Storage.Migrations;

/// <inheritdoc />
public partial class _20261224094728_CollapsedSections : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "CollapsedSection",
            columns: table => new
            {
                SectionId = table.Column<Guid>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_CollapsedSection", x => x.SectionId);
            });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "CollapsedSection");
    }
}
