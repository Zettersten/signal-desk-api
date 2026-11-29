using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SignalDesk.Api.Data.Postgres.Migrations;

/// <inheritdoc />
public partial class _20261129214739_ProfileResearch : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "ProfileRevisions",
            columns: table => new
            {
                Id = table.Column<string>(type: "text", nullable: false),
                BatchId = table.Column<string>(type: "text", nullable: false),
                Entity = table.Column<string>(type: "text", nullable: false),
                EntityId = table.Column<string>(type: "text", nullable: false),
                AppliedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                BeforeJson = table.Column<string>(type: "text", nullable: false),
                AfterJson = table.Column<string>(type: "text", nullable: false),
                ManifestSha256 = table.Column<string>(type: "text", nullable: false)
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
