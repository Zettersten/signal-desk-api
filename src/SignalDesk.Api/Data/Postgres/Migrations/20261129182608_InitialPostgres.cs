using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace SignalDesk.Api.Data.Postgres.Migrations;

/// <inheritdoc />
public partial class _20261129182608_InitialPostgres : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "AiExecutions",
            columns: table => new
            {
                Id = table.Column<string>(type: "text", nullable: false),
                Provider = table.Column<string>(type: "text", nullable: false),
                Operation = table.Column<string>(type: "text", nullable: false),
                Model = table.Column<string>(type: "text", nullable: false),
                Version = table.Column<string>(type: "text", nullable: false),
                InputHash = table.Column<string>(type: "text", nullable: false),
                CreatedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                Status = table.Column<string>(type: "text", nullable: false),
                ReservedUsd = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: false),
                Units = table.Column<int>(type: "integer", nullable: false),
                RequestId = table.Column<string>(type: "text", nullable: true),
                InputTokens = table.Column<long>(type: "bigint", nullable: true),
                OutputTokens = table.Column<long>(type: "bigint", nullable: true),
                ResultJson = table.Column<string>(type: "text", nullable: true),
                ResolutionNote = table.Column<string>(type: "text", nullable: true),
                ResolvedBy = table.Column<string>(type: "text", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AiExecutions", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "Competitors",
            columns: table => new
            {
                Id = table.Column<string>(type: "text", nullable: false),
                Name = table.Column<string>(type: "text", nullable: false),
                AliasesJson = table.Column<string>(type: "text", nullable: false),
                ProfileJson = table.Column<string>(type: "text", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Competitors", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "Dataset",
            columns: table => new
            {
                Id = table.Column<int>(type: "integer", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                Mode = table.Column<string>(type: "text", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Dataset", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "Jobs",
            columns: table => new
            {
                TrackingID = table.Column<Guid>(type: "uuid", nullable: false),
                QueueID = table.Column<string>(type: "text", nullable: false),
                PayloadJson = table.Column<string>(type: "text", nullable: false),
                ExecuteAfter = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                ExpireOn = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                DequeueAfter = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                IsComplete = table.Column<bool>(type: "boolean", nullable: false),
                Attempts = table.Column<int>(type: "integer", nullable: false),
                State = table.Column<string>(type: "text", nullable: false),
                Error = table.Column<string>(type: "text", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Jobs", x => x.TrackingID);
            });

        migrationBuilder.CreateTable(
            name: "Publishers",
            columns: table => new
            {
                Id = table.Column<string>(type: "text", nullable: false),
                Name = table.Column<string>(type: "text", nullable: false),
                Website = table.Column<string>(type: "text", nullable: false),
                TopicsJson = table.Column<string>(type: "text", nullable: false),
                ProfileJson = table.Column<string>(type: "text", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Publishers", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "Runs",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                SourceId = table.Column<string>(type: "text", nullable: false),
                State = table.Column<string>(type: "text", nullable: false),
                JobTrackingId = table.Column<Guid>(type: "uuid", nullable: true),
                CreatedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                FinishedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                Discovered = table.Column<int>(type: "integer", nullable: false),
                Published = table.Column<int>(type: "integer", nullable: false),
                Reviewed = table.Column<int>(type: "integer", nullable: false),
                Error = table.Column<string>(type: "text", nullable: true),
                Step = table.Column<string>(type: "text", nullable: true),
                Processed = table.Column<int>(type: "integer", nullable: false),
                Total = table.Column<int>(type: "integer", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Runs", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "Activities",
            columns: table => new
            {
                Id = table.Column<string>(type: "text", nullable: false),
                CompetitorId = table.Column<string>(type: "text", nullable: false),
                CreatedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                PayloadJson = table.Column<string>(type: "text", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Activities", x => x.Id);
                table.ForeignKey(
                    name: "FK_Activities_Competitors_CompetitorId",
                    column: x => x.CompetitorId,
                    principalTable: "Competitors",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "Sources",
            columns: table => new
            {
                Id = table.Column<string>(type: "text", nullable: false),
                PublisherId = table.Column<string>(type: "text", nullable: false),
                Url = table.Column<string>(type: "text", nullable: false),
                Kind = table.Column<string>(type: "text", nullable: false),
                Approved = table.Column<bool>(type: "boolean", nullable: false),
                AllowArticleCapture = table.Column<bool>(type: "boolean", nullable: false),
                RightsAcknowledgement = table.Column<string>(type: "text", nullable: true),
                Status = table.Column<string>(type: "text", nullable: false),
                NextDueUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                LastAttemptUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                LastSuccessUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                ETag = table.Column<string>(type: "text", nullable: true),
                LastModified = table.Column<string>(type: "text", nullable: true),
                UrlHash = table.Column<string>(type: "text", nullable: true, computedColumnSql: "md5(\"Url\")", stored: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Sources", x => x.Id);
                table.ForeignKey(
                    name: "FK_Sources_Publishers_PublisherId",
                    column: x => x.PublisherId,
                    principalTable: "Publishers",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "Documents",
            columns: table => new
            {
                Id = table.Column<string>(type: "text", nullable: false),
                SourceId = table.Column<string>(type: "text", nullable: false),
                CanonicalUrl = table.Column<string>(type: "text", nullable: false),
                Title = table.Column<string>(type: "text", nullable: false),
                PublishedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                DatePrecision = table.Column<string>(type: "text", nullable: false),
                FetchedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                ContentHash = table.Column<string>(type: "text", nullable: false),
                ParagraphsJson = table.Column<string>(type: "text", nullable: false),
                Availability = table.Column<string>(type: "text", nullable: false),
                State = table.Column<string>(type: "text", nullable: false),
                CanonicalUrlHash = table.Column<string>(type: "text", nullable: true, computedColumnSql: "md5(\"CanonicalUrl\")", stored: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Documents", x => x.Id);
                table.ForeignKey(
                    name: "FK_Documents_Sources_SourceId",
                    column: x => x.SourceId,
                    principalTable: "Sources",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "SearchHits",
            columns: table => new
            {
                Id = table.Column<string>(type: "text", nullable: false),
                SourceId = table.Column<string>(type: "text", nullable: false),
                Url = table.Column<string>(type: "text", nullable: false),
                RequestId = table.Column<string>(type: "text", nullable: false),
                Title = table.Column<string>(type: "text", nullable: false),
                Snippet = table.Column<string>(type: "text", nullable: false),
                Date = table.Column<string>(type: "text", nullable: true),
                DiscoveredUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                LastCheckedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                State = table.Column<string>(type: "text", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SearchHits", x => x.Id);
                table.ForeignKey(
                    name: "FK_SearchHits_Sources_SourceId",
                    column: x => x.SourceId,
                    principalTable: "Sources",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "Facts",
            columns: table => new
            {
                Id = table.Column<string>(type: "text", nullable: false),
                CompetitorId = table.Column<string>(type: "text", nullable: false),
                DocumentId = table.Column<string>(type: "text", nullable: false),
                Kind = table.Column<string>(type: "text", nullable: false),
                Label = table.Column<string>(type: "text", nullable: false),
                Value = table.Column<string>(type: "text", nullable: false),
                Currency = table.Column<string>(type: "text", nullable: true),
                Period = table.Column<string>(type: "text", nullable: true),
                EvidenceJson = table.Column<string>(type: "text", nullable: false),
                Approved = table.Column<bool>(type: "boolean", nullable: false),
                LabelHash = table.Column<string>(type: "text", nullable: true, computedColumnSql: "md5(\"Label\")", stored: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Facts", x => x.Id);
                table.ForeignKey(
                    name: "FK_Facts_Competitors_CompetitorId",
                    column: x => x.CompetitorId,
                    principalTable: "Competitors",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Facts_Documents_DocumentId",
                    column: x => x.DocumentId,
                    principalTable: "Documents",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "Reviews",
            columns: table => new
            {
                Id = table.Column<string>(type: "text", nullable: false),
                DocumentId = table.Column<string>(type: "text", nullable: false),
                Reason = table.Column<string>(type: "text", nullable: false),
                State = table.Column<string>(type: "text", nullable: false),
                ProposalJson = table.Column<string>(type: "text", nullable: true),
                CreatedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                DecidedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                DecidedBy = table.Column<string>(type: "text", nullable: true),
                DecisionNote = table.Column<string>(type: "text", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Reviews", x => x.Id);
                table.ForeignKey(
                    name: "FK_Reviews_Documents_DocumentId",
                    column: x => x.DocumentId,
                    principalTable: "Documents",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "Signals",
            columns: table => new
            {
                Id = table.Column<string>(type: "text", nullable: false),
                CompetitorId = table.Column<string>(type: "text", nullable: false),
                PublisherId = table.Column<string>(type: "text", nullable: false),
                DocumentId = table.Column<string>(type: "text", nullable: true),
                PublishedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                Importance = table.Column<int>(type: "integer", nullable: false),
                Category = table.Column<string>(type: "text", nullable: false),
                PayloadJson = table.Column<string>(type: "text", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Signals", x => x.Id);
                table.CheckConstraint("CK_Importance", "\"Importance\" BETWEEN 0 AND 100");
                table.ForeignKey(
                    name: "FK_Signals_Competitors_CompetitorId",
                    column: x => x.CompetitorId,
                    principalTable: "Competitors",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Signals_Documents_DocumentId",
                    column: x => x.DocumentId,
                    principalTable: "Documents",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Signals_Publishers_PublisherId",
                    column: x => x.PublisherId,
                    principalTable: "Publishers",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_Activities_CompetitorId",
            table: "Activities",
            column: "CompetitorId");

        migrationBuilder.CreateIndex(
            name: "IX_AiExecutions_Provider_Operation_InputHash_CreatedUtc",
            table: "AiExecutions",
            columns: new[] { "Provider", "Operation", "InputHash", "CreatedUtc" });

        migrationBuilder.CreateIndex(
            name: "IX_Documents_CanonicalUrlHash_ContentHash",
            table: "Documents",
            columns: new[] { "CanonicalUrlHash", "ContentHash" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Documents_SourceId",
            table: "Documents",
            column: "SourceId");

        migrationBuilder.CreateIndex(
            name: "IX_Facts_CompetitorId_DocumentId_Kind_LabelHash",
            table: "Facts",
            columns: new[] { "CompetitorId", "DocumentId", "Kind", "LabelHash" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Facts_DocumentId",
            table: "Facts",
            column: "DocumentId");

        migrationBuilder.CreateIndex(
            name: "IX_Jobs_QueueID_IsComplete_ExecuteAfter",
            table: "Jobs",
            columns: new[] { "QueueID", "IsComplete", "ExecuteAfter" });

        migrationBuilder.CreateIndex(
            name: "IX_Reviews_DocumentId",
            table: "Reviews",
            column: "DocumentId",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Runs_SourceId",
            table: "Runs",
            column: "SourceId",
            unique: true,
            filter: "\"State\" IN ('queued', 'running', 'retry', 'deferred')");

        migrationBuilder.CreateIndex(
            name: "IX_SearchHits_SourceId",
            table: "SearchHits",
            column: "SourceId");

        migrationBuilder.CreateIndex(
            name: "IX_Signals_CompetitorId",
            table: "Signals",
            column: "CompetitorId");

        migrationBuilder.CreateIndex(
            name: "IX_Signals_DocumentId",
            table: "Signals",
            column: "DocumentId",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Signals_PublishedUtc_Id",
            table: "Signals",
            columns: new[] { "PublishedUtc", "Id" });

        migrationBuilder.CreateIndex(
            name: "IX_Signals_PublisherId",
            table: "Signals",
            column: "PublisherId");

        migrationBuilder.CreateIndex(
            name: "IX_Sources_PublisherId",
            table: "Sources",
            column: "PublisherId");

        migrationBuilder.CreateIndex(
            name: "IX_Sources_UrlHash",
            table: "Sources",
            column: "UrlHash",
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "Activities");

        migrationBuilder.DropTable(
            name: "AiExecutions");

        migrationBuilder.DropTable(
            name: "Dataset");

        migrationBuilder.DropTable(
            name: "Facts");

        migrationBuilder.DropTable(
            name: "Jobs");

        migrationBuilder.DropTable(
            name: "Reviews");

        migrationBuilder.DropTable(
            name: "Runs");

        migrationBuilder.DropTable(
            name: "SearchHits");

        migrationBuilder.DropTable(
            name: "Signals");

        migrationBuilder.DropTable(
            name: "Competitors");

        migrationBuilder.DropTable(
            name: "Documents");

        migrationBuilder.DropTable(
            name: "Sources");

        migrationBuilder.DropTable(
            name: "Publishers");
    }
}
