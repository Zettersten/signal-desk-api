using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SignalDesk.Api.Data.Migrations;

/// <inheritdoc />
public partial class _20261129215806_ScheduledIntelligence : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "SectorRecheckComplete",
            table: "Reviews",
            type: "INTEGER",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<DateTime>(
            name: "SectorRecheckedUtc",
            table: "Reviews",
            type: "TEXT",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "AnalysisRuns",
            columns: table => new
            {
                Id = table.Column<string>(type: "TEXT", nullable: false),
                CreatedUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                WindowStartUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                WindowEndUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                State = table.Column<string>(type: "TEXT", nullable: false),
                Trigger = table.Column<string>(type: "TEXT", nullable: false),
                NextAttemptUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                LeaseUntilUtc = table.Column<DateTime>(type: "TEXT", nullable: true),
                FinishedUtc = table.Column<DateTime>(type: "TEXT", nullable: true),
                Attempts = table.Column<int>(type: "INTEGER", nullable: false),
                InputHash = table.Column<string>(type: "TEXT", nullable: false),
                InputJson = table.Column<string>(type: "TEXT", nullable: false),
                DraftJson = table.Column<string>(type: "TEXT", nullable: true),
                ResultJson = table.Column<string>(type: "TEXT", nullable: true),
                Error = table.Column<string>(type: "TEXT", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AnalysisRuns", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "SectorSignals",
            columns: table => new
            {
                Id = table.Column<string>(type: "TEXT", nullable: false),
                DocumentId = table.Column<string>(type: "TEXT", nullable: false),
                PublishedUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                CreatedUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                Category = table.Column<string>(type: "TEXT", nullable: false),
                PayloadJson = table.Column<string>(type: "TEXT", nullable: false)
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
