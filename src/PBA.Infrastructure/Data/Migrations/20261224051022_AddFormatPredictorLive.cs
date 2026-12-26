using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PBA.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddFormatPredictorLive : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "Requested",
                table: "QuotaLedgerEntries",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Returned",
                table: "QuotaLedgerEntries",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Step",
                table: "QuotaLedgerEntries",
                type: "character varying(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "CollectorPassRuns",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    QuotaDay = table.Column<DateOnly>(type: "date", nullable: false),
                    Source = table.Column<int>(type: "integer", nullable: false),
                    Attempt = table.Column<int>(type: "integer", nullable: false),
                    StartedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CompletedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    Settings = table.Column<string>(type: "jsonb", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CollectorPassRuns", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CollectorRetentionRefusals",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    QuotaDay = table.Column<DateOnly>(type: "date", nullable: false),
                    Source = table.Column<int>(type: "integer", nullable: false),
                    Count = table.Column<int>(type: "integer", nullable: false),
                    FirstAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    LastAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    LastReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CollectorRetentionRefusals", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CollectorStepRuns",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CollectorPassRunId = table.Column<Guid>(type: "uuid", nullable: false),
                    Step = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    Ending = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    Due = table.Column<int>(type: "integer", nullable: false),
                    Done = table.Column<int>(type: "integer", nullable: false),
                    Refusals = table.Column<int>(type: "integer", nullable: false),
                    EndedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CollectorStepRuns", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CollectorStepRuns_CollectorPassRuns_CollectorPassRunId",
                        column: x => x.CollectorPassRunId,
                        principalTable: "CollectorPassRuns",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CollectorPassRuns_QuotaDay_Source_Attempt",
                table: "CollectorPassRuns",
                columns: new[] { "QuotaDay", "Source", "Attempt" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CollectorPassRuns_StartedAt",
                table: "CollectorPassRuns",
                column: "StartedAt");

            migrationBuilder.CreateIndex(
                name: "IX_CollectorRetentionRefusals_LastAt",
                table: "CollectorRetentionRefusals",
                column: "LastAt");

            migrationBuilder.CreateIndex(
                name: "IX_CollectorRetentionRefusals_QuotaDay_Source",
                table: "CollectorRetentionRefusals",
                columns: new[] { "QuotaDay", "Source" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CollectorStepRuns_CollectorPassRunId_Step",
                table: "CollectorStepRuns",
                columns: new[] { "CollectorPassRunId", "Step" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CollectorStepRuns_EndedAt",
                table: "CollectorStepRuns",
                column: "EndedAt");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CollectorRetentionRefusals");

            migrationBuilder.DropTable(
                name: "CollectorStepRuns");

            migrationBuilder.DropTable(
                name: "CollectorPassRuns");

            migrationBuilder.DropColumn(
                name: "Requested",
                table: "QuotaLedgerEntries");

            migrationBuilder.DropColumn(
                name: "Returned",
                table: "QuotaLedgerEntries");

            migrationBuilder.DropColumn(
                name: "Step",
                table: "QuotaLedgerEntries");
        }
    }
}
