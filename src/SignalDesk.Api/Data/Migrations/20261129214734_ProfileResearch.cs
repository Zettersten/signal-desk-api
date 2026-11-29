using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SignalDesk.Api.Data.Migrations;

/// <inheritdoc />
public partial class _20261129214734_ProfileResearch : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "ProfileRevisions",
            columns: table => new
            {
                Id = table.Column<string>(type: "TEXT", nullable: false),
                BatchId = table.Column<string>(type: "TEXT", nullable: false),
                Entity = table.Column<string>(type: "TEXT", nullable: false),
                EntityId = table.Column<string>(type: "TEXT", nullable: false),
                AppliedUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                BeforeJson = table.Column<string>(type: "TEXT", nullable: false),
                AfterJson = table.Column<string>(type: "TEXT", nullable: false),
                ManifestSha256 = table.Column<string>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ProfileRevisions", x => x.Id);
            });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "ProfileRevisions");
    }
}
