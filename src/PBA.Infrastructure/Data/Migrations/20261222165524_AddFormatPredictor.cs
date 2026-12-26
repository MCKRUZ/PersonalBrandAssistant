using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PBA.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddFormatPredictor : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "FormatDefinitions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Key = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Description = table.Column<string>(type: "text", nullable: false),
                    ExpectedLength = table.Column<int>(type: "integer", nullable: false),
                    SearchQueries = table.Column<string>(type: "jsonb", nullable: false),
                    AiFeasibility = table.Column<int>(type: "integer", nullable: false),
                    WorkPerVideo = table.Column<int>(type: "integer", nullable: false),
                    RatingStatus = table.Column<int>(type: "integer", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FormatDefinitions", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "QuotaLedgerEntries",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    QuotaDay = table.Column<DateOnly>(type: "date", nullable: false),
                    Bucket = table.Column<int>(type: "integer", nullable: false),
                    Method = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Units = table.Column<int>(type: "integer", nullable: false),
                    Source = table.Column<int>(type: "integer", nullable: false),
                    Outcome = table.Column<int>(type: "integer", nullable: false),
                    At = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_QuotaLedgerEntries", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "RetentionRuns",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    StartedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CompletedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ApprovedAtRun = table.Column<bool>(type: "boolean", nullable: false),
                    ApprovalDependentDeletesSkipped = table.Column<bool>(type: "boolean", nullable: false),
                    DeletedByTable = table.Column<string>(type: "jsonb", nullable: false),
                    FailedTables = table.Column<string>(type: "jsonb", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RetentionRuns", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CohortChannels",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ChannelId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    StratumFormatId = table.Column<Guid>(type: "uuid", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    FirstFoundAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    EnrolledAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    AgeAtEnrolmentDays = table.Column<int>(type: "integer", nullable: true),
                    ReusedAccount = table.Column<bool>(type: "boolean", nullable: false),
                    EvaluationCount = table.Column<int>(type: "integer", nullable: false),
                    NextEvaluationAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    LastConfirmedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    Source = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CohortChannels", x => x.Id);
                    table.CheckConstraint("CK_CohortChannels_FixtureIdPrefix", "\"Source\" <> 1 OR left(\"ChannelId\", 8) = 'FIXTURE_'");
                    table.ForeignKey(
                        name: "FK_CohortChannels_FormatDefinitions_StratumFormatId",
                        column: x => x.StratumFormatId,
                        principalTable: "FormatDefinitions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "DiscoveryRuns",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    FormatDefinitionId = table.Column<Guid>(type: "uuid", nullable: false),
                    Query = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    PublishedAfter = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    RanAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ResultCount = table.Column<int>(type: "integer", nullable: false),
                    Source = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DiscoveryRuns", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DiscoveryRuns_FormatDefinitions_FormatDefinitionId",
                        column: x => x.FormatDefinitionId,
                        principalTable: "FormatDefinitions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CohortChannelMetadata",
                columns: table => new
                {
                    CohortChannelId = table.Column<Guid>(type: "uuid", nullable: false),
                    AccountCreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UploadsPlaylistId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    RefreshedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Source = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CohortChannelMetadata", x => x.CohortChannelId);
                    table.ForeignKey(
                        name: "FK_CohortChannelMetadata_CohortChannels_CohortChannelId",
                        column: x => x.CohortChannelId,
                        principalTable: "CohortChannels",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "CohortChannelSnapshots",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CohortChannelId = table.Column<Guid>(type: "uuid", nullable: false),
                    CapturedOn = table.Column<DateOnly>(type: "date", nullable: false),
                    Subscribers = table.Column<long>(type: "bigint", nullable: true),
                    VideoCount = table.Column<long>(type: "bigint", nullable: false),
                    CapturedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Source = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CohortChannelSnapshots", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CohortChannelSnapshots_CohortChannels_CohortChannelId",
                        column: x => x.CohortChannelId,
                        principalTable: "CohortChannels",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "EnrolmentDecisions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CohortChannelId = table.Column<Guid>(type: "uuid", nullable: false),
                    DecidedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Outcome = table.Column<int>(type: "integer", nullable: false),
                    Reasons = table.Column<string>(type: "jsonb", nullable: false),
                    RulesVersion = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Source = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EnrolmentDecisions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_EnrolmentDecisions_CohortChannels_CohortChannelId",
                        column: x => x.CohortChannelId,
                        principalTable: "CohortChannels",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "DiscoveryHits",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    DiscoveryRunId = table.Column<Guid>(type: "uuid", nullable: false),
                    Rank = table.Column<int>(type: "integer", nullable: false),
                    VideoId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ChannelId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    FoundAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Source = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DiscoveryHits", x => x.Id);
                    table.CheckConstraint("CK_DiscoveryHits_FixtureIdPrefix", "\"Source\" <> 1 OR left(\"ChannelId\", 8) = 'FIXTURE_'");
                    table.ForeignKey(
                        name: "FK_DiscoveryHits_DiscoveryRuns_DiscoveryRunId",
                        column: x => x.DiscoveryRunId,
                        principalTable: "DiscoveryRuns",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CohortChannelMetadata_RefreshedAt",
                table: "CohortChannelMetadata",
                column: "RefreshedAt");

            migrationBuilder.CreateIndex(
                name: "IX_CohortChannelMetadata_Source",
                table: "CohortChannelMetadata",
                column: "Source");

            migrationBuilder.CreateIndex(
                name: "IX_CohortChannels_ChannelId",
                table: "CohortChannels",
                column: "ChannelId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CohortChannels_FirstFoundAt",
                table: "CohortChannels",
                column: "FirstFoundAt");

            migrationBuilder.CreateIndex(
                name: "IX_CohortChannels_LastConfirmedAt",
                table: "CohortChannels",
                column: "LastConfirmedAt");

            migrationBuilder.CreateIndex(
                name: "IX_CohortChannels_Source",
                table: "CohortChannels",
                column: "Source");

            migrationBuilder.CreateIndex(
                name: "IX_CohortChannels_StratumFormatId",
                table: "CohortChannels",
                column: "StratumFormatId");

            migrationBuilder.CreateIndex(
                name: "IX_CohortChannelSnapshots_CapturedAt",
                table: "CohortChannelSnapshots",
                column: "CapturedAt");

            migrationBuilder.CreateIndex(
                name: "IX_CohortChannelSnapshots_CohortChannelId_CapturedOn",
                table: "CohortChannelSnapshots",
                columns: new[] { "CohortChannelId", "CapturedOn" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CohortChannelSnapshots_Source",
                table: "CohortChannelSnapshots",
                column: "Source");

            migrationBuilder.CreateIndex(
                name: "IX_DiscoveryHits_DiscoveryRunId",
                table: "DiscoveryHits",
                column: "DiscoveryRunId");

            migrationBuilder.CreateIndex(
                name: "IX_DiscoveryHits_FoundAt",
                table: "DiscoveryHits",
                column: "FoundAt");

            migrationBuilder.CreateIndex(
                name: "IX_DiscoveryHits_Source",
                table: "DiscoveryHits",
                column: "Source");

            migrationBuilder.CreateIndex(
                name: "IX_DiscoveryRuns_FormatDefinitionId",
                table: "DiscoveryRuns",
                column: "FormatDefinitionId");

            migrationBuilder.CreateIndex(
                name: "IX_DiscoveryRuns_RanAt",
                table: "DiscoveryRuns",
                column: "RanAt");

            migrationBuilder.CreateIndex(
                name: "IX_DiscoveryRuns_Source",
                table: "DiscoveryRuns",
                column: "Source");

            migrationBuilder.CreateIndex(
                name: "IX_EnrolmentDecisions_CohortChannelId",
                table: "EnrolmentDecisions",
                column: "CohortChannelId");

            migrationBuilder.CreateIndex(
                name: "IX_EnrolmentDecisions_DecidedAt",
                table: "EnrolmentDecisions",
                column: "DecidedAt");

            migrationBuilder.CreateIndex(
                name: "IX_EnrolmentDecisions_Source",
                table: "EnrolmentDecisions",
                column: "Source");

            migrationBuilder.CreateIndex(
                name: "IX_FormatDefinitions_CreatedAt",
                table: "FormatDefinitions",
                column: "CreatedAt");

            migrationBuilder.CreateIndex(
                name: "IX_FormatDefinitions_Key",
                table: "FormatDefinitions",
                column: "Key",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_QuotaLedgerEntries_At",
                table: "QuotaLedgerEntries",
                column: "At");

            migrationBuilder.CreateIndex(
                name: "IX_QuotaLedgerEntries_QuotaDay_Bucket_Source",
                table: "QuotaLedgerEntries",
                columns: new[] { "QuotaDay", "Bucket", "Source" });

            migrationBuilder.CreateIndex(
                name: "IX_QuotaLedgerEntries_Source",
                table: "QuotaLedgerEntries",
                column: "Source");

            migrationBuilder.CreateIndex(
                name: "IX_RetentionRuns_StartedAt",
                table: "RetentionRuns",
                column: "StartedAt");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CohortChannelMetadata");

            migrationBuilder.DropTable(
                name: "CohortChannelSnapshots");

            migrationBuilder.DropTable(
                name: "DiscoveryHits");

            migrationBuilder.DropTable(
                name: "EnrolmentDecisions");

            migrationBuilder.DropTable(
                name: "QuotaLedgerEntries");

            migrationBuilder.DropTable(
                name: "RetentionRuns");

            migrationBuilder.DropTable(
                name: "DiscoveryRuns");

            migrationBuilder.DropTable(
                name: "CohortChannels");

            migrationBuilder.DropTable(
                name: "FormatDefinitions");
        }
    }
}
