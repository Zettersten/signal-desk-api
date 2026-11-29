using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SignalDesk.Api.Data.Postgres.Migrations;

/// <inheritdoc />
public partial class _20261129215811_ScheduledIntelligence : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "SectorRecheckComplete",
            table: "Reviews",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<DateTime>(
            name: "SectorRecheckedUtc",
            table: "Reviews",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "AnalysisRuns",
            columns: table => new
            {
                Id = table.Column<string>(type: "text", nullable: false),
                CreatedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                WindowStartUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                WindowEndUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                State = table.Column<string>(type: "text", nullable: false),
                Trigger = table.Column<string>(type: "text", nullable: false),
                NextAttemptUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                LeaseUntilUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                FinishedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                Attempts = table.Column<int>(type: "integer", nullable: false),
                InputHash = table.Column<string>(type: "text", nullable: false),
                InputJson = table.Column<string>(type: "text", nullable: false),
                DraftJson = table.Column<string>(type: "text", nullable: true),
                ResultJson = table.Column<string>(type: "text", nullable: true),
                Error = table.Column<string>(type: "text", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AnalysisRuns", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "SectorSignals",
            columns: table => new
            {
                Id = table.Column<string>(type: "text", nullable: false),
                DocumentId = table.Column<string>(type: "text", nullable: false),
                PublishedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                Category = table.Column<string>(type: "text", nullable: false),
                PayloadJson = table.Column<string>(type: "text", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SectorSignals", x => x.Id);
                table.ForeignKey(
                    name: "FK_SectorSignals_Documents_DocumentId",
                    column: x => x.DocumentId,
                    principalTable: "Documents",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_AnalysisRuns_State_NextAttemptUtc",
            table: "AnalysisRuns",
            columns: new[] { "State", "NextAttemptUtc" });

        migrationBuilder.CreateIndex(
            name: "IX_SectorSignals_DocumentId",
            table: "SectorSignals",
            column: "DocumentId",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_SectorSignals_PublishedUtc",
            table: "SectorSignals",
            column: "PublishedUtc");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "AnalysisRuns");

        migrationBuilder.DropTable(
            name: "SectorSignals");

        migrationBuilder.DropColumn(
            name: "SectorRecheckComplete",
            table: "Reviews");

        migrationBuilder.DropColumn(
            name: "SectorRecheckedUtc",
            table: "Reviews");
    }
}
