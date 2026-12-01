using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace SignalDesk.Api.Data.Postgres.Migrations;

/// <inheritdoc />
public partial class _20261201220035_ArticleHeroImages : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "ArticleImages",
            columns: table => new
            {
                DocumentId = table.Column<string>(type: "text", nullable: false),
                SourceUrl = table.Column<string>(type: "text", nullable: false),
                ImageJson = table.Column<string>(type: "text", nullable: false),
                Jpeg = table.Column<byte[]>(type: "bytea", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ArticleImages", x => x.DocumentId);
                table.ForeignKey(
                    name: "FK_ArticleImages_Documents_DocumentId",
                    column: x => x.DocumentId,
                    principalTable: "Documents",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "ArticleImages");
    }
}
