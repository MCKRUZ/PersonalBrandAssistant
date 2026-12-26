using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PBA.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddFormatPredictorLabelling : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "TitleChangedAt",
                table: "CohortVideos",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "LabelCheckSamples",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Seed = table.Column<int>(type: "integer", nullable: false),
                    LabellerVersion = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    RequestedSize = table.Column<int>(type: "integer", nullable: false),
                    DrawnSize = table.Column<int>(type: "integer", nullable: false),
                    EligibleVideos = table.Column<int>(type: "integer", nullable: false),
                    EligibleChannels = table.Column<int>(type: "integer", nullable: false),
                    Source = table.Column<int>(type: "integer", nullable: false),
                    ClosedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    FormatAgreements = table.Column<int>(type: "integer", nullable: true),
                    StoryAgreements = table.Column<int>(type: "integer", nullable: true),
                    BothAgreements = table.Column<int>(type: "integer", nullable: true),
                    Answered = table.Column<int>(type: "integer", nullable: true),
                    Excluded = table.Column<int>(type: "integer", nullable: true),
                    Gate = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LabelCheckSamples", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "LabellerVersionRecords",
                columns: table => new
                {
                    Source = table.Column<int>(type: "integer", nullable: false),
                    LabellerVersion = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    PromptHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    FormatIds = table.Column<string>(type: "jsonb", nullable: false),
                    CheckGate = table.Column<int>(type: "integer", nullable: true),
                    CheckClosedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CheckSampleId = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LabellerVersionRecords", x => new { x.Source, x.LabellerVersion });
                });

            migrationBuilder.CreateTable(
                name: "LabellingCalls",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    At = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    QuotaDay = table.Column<DateOnly>(type: "date", nullable: false),
                    CohortVideoId = table.Column<Guid>(type: "uuid", nullable: false),
                    LabellerVersion = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Source = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LabellingCalls", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "VideoLabels",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CohortVideoId = table.Column<Guid>(type: "uuid", nullable: false),
                    LabellerVersion = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    RequestedModel = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    PromptHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Calls = table.Column<int>(type: "integer", nullable: false),
                    Attempts = table.Column<int>(type: "integer", nullable: false),
                    CallFailures = table.Column<int>(type: "integer", nullable: false),
                    FirstAttemptAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    LastAttemptAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    LastError = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    ExhaustedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    LabelledAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    FormatDefinitionId = table.Column<Guid>(type: "uuid", nullable: true),
                    IsNoneOfThese = table.Column<bool>(type: "boolean", nullable: false),
                    StoryType = table.Column<int>(type: "integer", nullable: true),
                    Source = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_VideoLabels", x => x.Id);
                    table.ForeignKey(
                        name: "FK_VideoLabels_CohortVideos_CohortVideoId",
                        column: x => x.CohortVideoId,
                        principalTable: "CohortVideos",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_VideoLabels_FormatDefinitions_FormatDefinitionId",
                        column: x => x.FormatDefinitionId,
                        principalTable: "FormatDefinitions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "LabelCheckItems",
                columns: table => new
                {
                    SampleId = table.Column<Guid>(type: "uuid", nullable: false),
                    Position = table.Column<int>(type: "integer", nullable: false),
                    CohortVideoId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    LlmFormatDefinitionId = table.Column<Guid>(type: "uuid", nullable: true),
                    LlmIsNoneOfThese = table.Column<bool>(type: "boolean", nullable: false),
                    LlmStoryType = table.Column<int>(type: "integer", nullable: true),
                    LlmFailed = table.Column<bool>(type: "boolean", nullable: false),
                    OwnerFormatDefinitionId = table.Column<Guid>(type: "uuid", nullable: true),
                    OwnerIsNoneOfThese = table.Column<bool>(type: "boolean", nullable: false),
                    OwnerStoryType = table.Column<int>(type: "integer", nullable: true),
                    AnsweredAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    DroppedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    DropReason = table.Column<int>(type: "integer", nullable: true),
                    Source = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LabelCheckItems", x => new { x.SampleId, x.Position });
                    table.ForeignKey(
                        name: "FK_LabelCheckItems_CohortVideos_CohortVideoId",
                        column: x => x.CohortVideoId,
                        principalTable: "CohortVideos",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_LabelCheckItems_FormatDefinitions_LlmFormatDefinitionId",
                        column: x => x.LlmFormatDefinitionId,
                        principalTable: "FormatDefinitions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LabelCheckItems_FormatDefinitions_OwnerFormatDefinitionId",
                        column: x => x.OwnerFormatDefinitionId,
                        principalTable: "FormatDefinitions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LabelCheckItems_LabelCheckSamples_SampleId",
                        column: x => x.SampleId,
                        principalTable: "LabelCheckSamples",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_LabelCheckItems_CohortVideoId",
                table: "LabelCheckItems",
                column: "CohortVideoId");

            migrationBuilder.CreateIndex(
                name: "IX_LabelCheckItems_CreatedAt",
                table: "LabelCheckItems",
                column: "CreatedAt");

            migrationBuilder.CreateIndex(
                name: "IX_LabelCheckItems_LlmFormatDefinitionId",
                table: "LabelCheckItems",
                column: "LlmFormatDefinitionId");

            migrationBuilder.CreateIndex(
                name: "IX_LabelCheckItems_OwnerFormatDefinitionId",
                table: "LabelCheckItems",
                column: "OwnerFormatDefinitionId");

            migrationBuilder.CreateIndex(
                name: "IX_LabelCheckSamples_CreatedAt",
                table: "LabelCheckSamples",
                column: "CreatedAt");

            migrationBuilder.CreateIndex(
                name: "IX_LabelCheckSamples_OneOpenPerVersion",
                table: "LabelCheckSamples",
                columns: new[] { "Source", "LabellerVersion" },
                unique: true,
                filter: "\"ClosedAt\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_LabellingCalls_At",
                table: "LabellingCalls",
                column: "At");

            migrationBuilder.CreateIndex(
                name: "IX_LabellingCalls_QuotaDay_Source",
                table: "LabellingCalls",
                columns: new[] { "QuotaDay", "Source" });

            migrationBuilder.CreateIndex(
                name: "IX_VideoLabels_CohortVideoId_LabellerVersion",
                table: "VideoLabels",
                columns: new[] { "CohortVideoId", "LabellerVersion" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_VideoLabels_FirstAttemptAt",
                table: "VideoLabels",
                column: "FirstAttemptAt");

            migrationBuilder.CreateIndex(
                name: "IX_VideoLabels_FormatDefinitionId",
                table: "VideoLabels",
                column: "FormatDefinitionId");

            migrationBuilder.CreateIndex(
                name: "IX_VideoLabels_Source",
                table: "VideoLabels",
                column: "Source");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "LabelCheckItems");

            migrationBuilder.DropTable(
                name: "LabellerVersionRecords");

            migrationBuilder.DropTable(
                name: "LabellingCalls");

            migrationBuilder.DropTable(
                name: "VideoLabels");

            migrationBuilder.DropTable(
                name: "LabelCheckSamples");

            migrationBuilder.DropColumn(
                name: "TitleChangedAt",
                table: "CohortVideos");
        }
    }
}
