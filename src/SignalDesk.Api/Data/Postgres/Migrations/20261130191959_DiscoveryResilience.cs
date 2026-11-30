using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SignalDesk.Api.Data.Postgres.Migrations;

/// <inheritdoc />
public partial class _20261130191959_DiscoveryResilience : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "DiscoveryError",
            table: "Runs",
            type: "text",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "DiscoveryMethod",
            table: "Runs",
            type: "text",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "ErrorCode",
            table: "AiExecutions",
            type: "text",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "ResponseSha256",
            table: "AiExecutions",
            type: "text",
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
