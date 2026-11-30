using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SignalDesk.Api.Data.Migrations;

/// <inheritdoc />
public partial class _20261130191952_DiscoveryResilience : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "DiscoveryError",
            table: "Runs",
            type: "TEXT",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "DiscoveryMethod",
            table: "Runs",
            type: "TEXT",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "ErrorCode",
            table: "AiExecutions",
            type: "TEXT",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "ResponseSha256",
            table: "AiExecutions",
            type: "TEXT",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "DiscoveryError",
            table: "Runs");

        migrationBuilder.DropColumn(
            name: "DiscoveryMethod",
            table: "Runs");

        migrationBuilder.DropColumn(
            name: "ErrorCode",
            table: "AiExecutions");

        migrationBuilder.DropColumn(
            name: "ResponseSha256",
            table: "AiExecutions");
    }
}
