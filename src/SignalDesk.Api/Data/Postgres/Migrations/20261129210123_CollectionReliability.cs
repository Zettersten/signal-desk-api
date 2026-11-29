using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SignalDesk.Api.Data.Postgres.Migrations;

/// <inheritdoc />
public partial class _20261129210123_CollectionReliability : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "ConsecutiveFailures",
            table: "Sources",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<int>(
            name: "IntervalMinutes",
            table: "Sources",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<string>(
            name: "LastError",
            table: "Sources",
            type: "text",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "LookbackDays",
            table: "Sources",
            type: "integer",
            nullable: false,
            defaultValue: 30);

        migrationBuilder.AddColumn<int>(
            name: "MaxDocumentsPerRun",
            table: "Sources",
            type: "integer",
            nullable: false,
            defaultValue: 8);

        migrationBuilder.AddColumn<int>(
            name: "Attempts",
            table: "SearchHits",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<string>(
            name: "Error",
            table: "SearchHits",
            type: "text",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "NextAttemptUtc",
            table: "SearchHits",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "Failed",
            table: "Runs",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<int>(
            name: "Skipped",
            table: "Runs",
            type: "integer",
            nullable: false,
            defaultValue: 0);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "ConsecutiveFailures",
            table: "Sources");

        migrationBuilder.DropColumn(
            name: "IntervalMinutes",
            table: "Sources");

        migrationBuilder.DropColumn(
            name: "LastError",
            table: "Sources");

        migrationBuilder.DropColumn(
            name: "LookbackDays",
            table: "Sources");

        migrationBuilder.DropColumn(
            name: "MaxDocumentsPerRun",
            table: "Sources");

        migrationBuilder.DropColumn(
            name: "Attempts",
            table: "SearchHits");

        migrationBuilder.DropColumn(
            name: "Error",
            table: "SearchHits");

        migrationBuilder.DropColumn(
            name: "NextAttemptUtc",
            table: "SearchHits");

        migrationBuilder.DropColumn(
            name: "Failed",
            table: "Runs");

        migrationBuilder.DropColumn(
            name: "Skipped",
            table: "Runs");
    }
}
