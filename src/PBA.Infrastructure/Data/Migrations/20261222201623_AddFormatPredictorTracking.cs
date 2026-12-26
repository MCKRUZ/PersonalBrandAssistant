using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PBA.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddFormatPredictorTracking : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CohortChannelTracking",
                columns: table => new
                {
                    CohortChannelId = table.Column<Guid>(type: "uuid", nullable: false),
                    StartedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Source = table.Column<int>(type: "integer", nullable: false),
                    UploadsChecksSucceeded = table.Column<int>(type: "integer", nullable: false),
                    UploadsChecksFailed = table.Column<int>(type: "integer", nullable: false),
                    LastSuccessfulCheckAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    LastUploadsCheckOn = table.Column<DateOnly>(type: "date", nullable: true),
                    WindowClosedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ConsecutiveMisses = table.Column<int>(type: "integer", nullable: false),
                    LastMissAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    AbsentSince = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    LastChannelCheckOn = table.Column<DateOnly>(type: "date", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CohortChannelTracking", x => x.CohortChannelId);
                    table.ForeignKey(
                        name: "FK_CohortChannelTracking_CohortChannels_CohortChannelId",
                        column: x => x.CohortChannelId,
                        principalTable: "CohortChannels",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "CohortVideos",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    VideoId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    CohortChannelId = table.Column<Guid>(type: "uuid", nullable: false),
                    FirstSeenAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    SettleBy = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    EarlySettleBy = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    ConsecutiveMisses = table.Column<int>(type: "integer", nullable: false),
                    LastMissAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    LastConfirmedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    LastSeenAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    AbsentSince = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    LastConfirmCheckOn = table.Column<DateOnly>(type: "date", nullable: true),
                    VanishedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ReappearedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    PublishTimeMismatch = table.Column<bool>(type: "boolean", nullable: false),
                    LikelyShort = table.Column<bool>(type: "boolean", nullable: true),
                    Source = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CohortVideos", x => x.Id);
                    table.CheckConstraint("CK_CohortVideos_FixtureIdPrefix", "\"Source\" <> 1 OR left(\"VideoId\", 8) = 'FIXTURE_'");
                    table.ForeignKey(
                        name: "FK_CohortVideos_CohortChannels_CohortChannelId",
                        column: x => x.CohortChannelId,
                        principalTable: "CohortChannels",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "CohortVideoFlags",
                columns: table => new
                {
                    CohortVideoId = table.Column<Guid>(type: "uuid", nullable: false),
                    MadeForKids = table.Column<bool>(type: "boolean", nullable: false),
                    CategoryId = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    RefreshedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Source = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CohortVideoFlags", x => x.CohortVideoId);
                    table.ForeignKey(
                        name: "FK_CohortVideoFlags_CohortVideos_CohortVideoId",
                        column: x => x.CohortVideoId,
                        principalTable: "CohortVideos",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "CohortVideoMetadata",
                columns: table => new
                {
                    CohortVideoId = table.Column<Guid>(type: "uuid", nullable: false),
                    PublishedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    DurationSeconds = table.Column<int>(type: "integer", nullable: false),
                    RefreshedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Source = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CohortVideoMetadata", x => x.CohortVideoId);
                    table.ForeignKey(
                        name: "FK_CohortVideoMetadata_CohortVideos_CohortVideoId",
                        column: x => x.CohortVideoId,
                        principalTable: "CohortVideos",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "CohortVideoOutcomes",
                columns: table => new
                {
                    CohortVideoId = table.Column<Guid>(type: "uuid", nullable: false),
                    Day = table.Column<int>(type: "integer", nullable: false),
                    SettledAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    DueAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    AgeHours = table.Column<double>(type: "double precision", nullable: true),
                    Level1 = table.Column<long>(type: "bigint", nullable: false),
                    Level2 = table.Column<long>(type: "bigint", nullable: false),
                    Level3 = table.Column<long>(type: "bigint", nullable: false),
                    ReachedLevel1 = table.Column<bool>(type: "boolean", nullable: true),
                    ReachedLevel2 = table.Column<bool>(type: "boolean", nullable: true),
                    ReachedLevel3 = table.Column<bool>(type: "boolean", nullable: true),
                    EpochStartedOn = table.Column<DateOnly>(type: "date", nullable: true),
                    CrossedEpochChange = table.Column<bool>(type: "boolean", nullable: false),
                    LikelyShort = table.Column<bool>(type: "boolean", nullable: true),
                    Source = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CohortVideoOutcomes", x => new { x.CohortVideoId, x.Day });
                    table.CheckConstraint("CK_CohortVideoOutcomes_MissingHasNoReading", "(\"Status\" = 2 AND \"AgeHours\" IS NULL AND \"ReachedLevel1\" IS NULL AND \"ReachedLevel2\" IS NULL AND \"ReachedLevel3\" IS NULL) OR (\"Status\" <> 2 AND \"AgeHours\" IS NOT NULL AND \"ReachedLevel1\" IS NOT NULL AND \"ReachedLevel2\" IS NOT NULL AND \"ReachedLevel3\" IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_CohortVideoOutcomes_CohortVideos_CohortVideoId",
                        column: x => x.CohortVideoId,
                        principalTable: "CohortVideos",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "CohortVideoSnapshots",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CohortVideoId = table.Column<Guid>(type: "uuid", nullable: false),
                    CapturedOn = table.Column<DateOnly>(type: "date", nullable: false),
                    Views = table.Column<long>(type: "bigint", nullable: false),
                    Likes = table.Column<long>(type: "bigint", nullable: true),
                    Comments = table.Column<long>(type: "bigint", nullable: true),
                    CapturedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Source = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CohortVideoSnapshots", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CohortVideoSnapshots_CohortVideos_CohortVideoId",
                        column: x => x.CohortVideoId,
                        principalTable: "CohortVideos",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "CohortVideoText",
                columns: table => new
                {
                    CohortVideoId = table.Column<Guid>(type: "uuid", nullable: false),
                    Title = table.Column<string>(type: "text", nullable: false),
                    RefreshedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Source = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CohortVideoText", x => x.CohortVideoId);
                    table.ForeignKey(
                        name: "FK_CohortVideoText_CohortVideos_CohortVideoId",
                        column: x => x.CohortVideoId,
                        principalTable: "CohortVideos",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CohortChannelTracking_Source",
                table: "CohortChannelTracking",
                column: "Source");

            migrationBuilder.CreateIndex(
                name: "IX_CohortChannelTracking_StartedAt",
                table: "CohortChannelTracking",
                column: "StartedAt");

            migrationBuilder.CreateIndex(
                name: "IX_CohortVideoFlags_RefreshedAt",
                table: "CohortVideoFlags",
                column: "RefreshedAt");

            migrationBuilder.CreateIndex(
                name: "IX_CohortVideoFlags_Source",
                table: "CohortVideoFlags",
                column: "Source");

            migrationBuilder.CreateIndex(
                name: "IX_CohortVideoMetadata_RefreshedAt",
                table: "CohortVideoMetadata",
                column: "RefreshedAt");

            migrationBuilder.CreateIndex(
                name: "IX_CohortVideoMetadata_Source",
                table: "CohortVideoMetadata",
                column: "Source");

            migrationBuilder.CreateIndex(
                name: "IX_CohortVideoOutcomes_SettledAt",
                table: "CohortVideoOutcomes",
                column: "SettledAt");

            migrationBuilder.CreateIndex(
                name: "IX_CohortVideoOutcomes_Source",
                table: "CohortVideoOutcomes",
                column: "Source");

            migrationBuilder.CreateIndex(
                name: "IX_CohortVideos_AbsentSince",
                table: "CohortVideos",
                column: "AbsentSince");

            migrationBuilder.CreateIndex(
                name: "IX_CohortVideos_CohortChannelId",
                table: "CohortVideos",
                column: "CohortChannelId");

            migrationBuilder.CreateIndex(
                name: "IX_CohortVideos_EarlySettleBy",
                table: "CohortVideos",
                column: "EarlySettleBy");

            migrationBuilder.CreateIndex(
                name: "IX_CohortVideos_FirstSeenAt",
                table: "CohortVideos",
                column: "FirstSeenAt");

            migrationBuilder.CreateIndex(
                name: "IX_CohortVideos_LastConfirmedAt",
                table: "CohortVideos",
                column: "LastConfirmedAt");

            migrationBuilder.CreateIndex(
                name: "IX_CohortVideos_SettleBy",
                table: "CohortVideos",
                column: "SettleBy");

            migrationBuilder.CreateIndex(
                name: "IX_CohortVideos_Source",
                table: "CohortVideos",
                column: "Source");

            migrationBuilder.CreateIndex(
                name: "IX_CohortVideos_Status",
                table: "CohortVideos",
                column: "Status");

            migrationBuilder.CreateIndex(
                name: "IX_CohortVideos_VideoId",
                table: "CohortVideos",
                column: "VideoId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CohortVideoSnapshots_CapturedAt",
                table: "CohortVideoSnapshots",
                column: "CapturedAt");

            migrationBuilder.CreateIndex(
                name: "IX_CohortVideoSnapshots_CohortVideoId_CapturedOn",
                table: "CohortVideoSnapshots",
                columns: new[] { "CohortVideoId", "CapturedOn" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CohortVideoSnapshots_Source",
                table: "CohortVideoSnapshots",
                column: "Source");

            migrationBuilder.CreateIndex(
                name: "IX_CohortVideoText_RefreshedAt",
                table: "CohortVideoText",
                column: "RefreshedAt");

            migrationBuilder.CreateIndex(
                name: "IX_CohortVideoText_Source",
                table: "CohortVideoText",
                column: "Source");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CohortChannelTracking");

            migrationBuilder.DropTable(
                name: "CohortVideoFlags");

            migrationBuilder.DropTable(
                name: "CohortVideoMetadata");

            migrationBuilder.DropTable(
                name: "CohortVideoOutcomes");

            migrationBuilder.DropTable(
                name: "CohortVideoSnapshots");

            migrationBuilder.DropTable(
                name: "CohortVideoText");

            migrationBuilder.DropTable(
                name: "CohortVideos");
        }
    }
}
