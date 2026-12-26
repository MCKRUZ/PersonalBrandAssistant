using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PBA.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddFormatPredictorOwner : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_DiscoveryHits_FixtureIdPrefix",
                table: "DiscoveryHits");

            migrationBuilder.DropCheckConstraint(
                name: "CK_CohortVideos_FixtureIdPrefix",
                table: "CohortVideos");

            migrationBuilder.DropCheckConstraint(
                name: "CK_CohortChannels_FixtureIdPrefix",
                table: "CohortChannels");

            migrationBuilder.CreateTable(
                name: "OwnerChannelNotes",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CohortChannelId = table.Column<Guid>(type: "uuid", nullable: false),
                    WrittenAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    Text = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    Source = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OwnerChannelNotes", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OwnerChannelNotes_CohortChannels_CohortChannelId",
                        column: x => x.CohortChannelId,
                        principalTable: "CohortChannels",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "OwnerPredictions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CohortChannelId = table.Column<Guid>(type: "uuid", nullable: false),
                    Kind = table.Column<int>(type: "integer", nullable: false),
                    ModelVersionId = table.Column<Guid>(type: "uuid", nullable: true),
                    Level = table.Column<long>(type: "bigint", nullable: false),
                    FormatId = table.Column<Guid>(type: "uuid", nullable: true),
                    PlannedLength = table.Column<int>(type: "integer", nullable: false),
                    Probability = table.Column<double>(type: "double precision", nullable: false),
                    Low = table.Column<double>(type: "double precision", nullable: false),
                    High = table.Column<double>(type: "double precision", nullable: false),
                    Channels = table.Column<int>(type: "integer", nullable: false),
                    Successes = table.Column<int>(type: "integer", nullable: true),
                    Failures = table.Column<int>(type: "integer", nullable: true),
                    Epoch = table.Column<DateOnly>(type: "date", nullable: true),
                    OutcomeSettingsJson = table.Column<string>(type: "jsonb", nullable: false),
                    OutcomeSettingsHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    InputsJson = table.Column<string>(type: "jsonb", nullable: false),
                    PredictedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    Source = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OwnerPredictions", x => x.Id);
                    table.CheckConstraint("CK_OwnerPredictions_CountsOnlyForBaselines", "(\"Kind\" = 2) = (\"Successes\" IS NULL) AND (\"Kind\" = 2) = (\"Failures\" IS NULL)");
                    table.CheckConstraint("CK_OwnerPredictions_ProbabilityInRange", "\"Probability\" >= 0 AND \"Probability\" <= 1 AND \"Low\" >= 0 AND \"High\" <= 1 AND \"Low\" <= \"High\"");
                    table.CheckConstraint("CK_OwnerPredictions_VersionOnlyForModelA", "(\"Kind\" = 2) = (\"ModelVersionId\" IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_OwnerPredictions_CohortChannels_CohortChannelId",
                        column: x => x.CohortChannelId,
                        principalTable: "CohortChannels",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "OwnerPredictionScores",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OwnerPredictionId = table.Column<Guid>(type: "uuid", nullable: false),
                    ScoredAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    Ending = table.Column<int>(type: "integer", nullable: false),
                    Reached = table.Column<bool>(type: "boolean", nullable: true),
                    Brier = table.Column<double>(type: "double precision", nullable: true),
                    WorstCaseBrier = table.Column<double>(type: "double precision", nullable: false),
                    StoppedPosting = table.Column<bool>(type: "boolean", nullable: false),
                    ViewCountEpochsJson = table.Column<string>(type: "jsonb", nullable: false),
                    Source = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OwnerPredictionScores", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OwnerPredictionScores_OwnerPredictions_OwnerPredictionId",
                        column: x => x.OwnerPredictionId,
                        principalTable: "OwnerPredictions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_DiscoveryHits_FixtureIdPrefix",
                table: "DiscoveryHits",
                sql: "\"Source\" NOT IN (1, 3) OR left(\"ChannelId\", 8) = 'FIXTURE_'");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CohortVideos_FixtureIdPrefix",
                table: "CohortVideos",
                sql: "\"Source\" NOT IN (1, 3) OR left(\"VideoId\", 8) = 'FIXTURE_'");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CohortChannels_FixtureIdPrefix",
                table: "CohortChannels",
                sql: "\"Source\" NOT IN (1, 3) OR left(\"ChannelId\", 8) = 'FIXTURE_'");

            migrationBuilder.CreateIndex(
                name: "IX_OwnerChannelNotes_CohortChannelId_WrittenAt",
                table: "OwnerChannelNotes",
                columns: new[] { "CohortChannelId", "WrittenAt" });

            migrationBuilder.CreateIndex(
                name: "IX_OwnerPredictions_CohortChannelId_Kind_Level",
                table: "OwnerPredictions",
                columns: new[] { "CohortChannelId", "Kind", "Level" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OwnerPredictions_PredictedAt",
                table: "OwnerPredictions",
                column: "PredictedAt");

            migrationBuilder.CreateIndex(
                name: "IX_OwnerPredictionScores_OwnerPredictionId",
                table: "OwnerPredictionScores",
                column: "OwnerPredictionId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OwnerPredictionScores_ScoredAt",
                table: "OwnerPredictionScores",
                column: "ScoredAt");

            // Slice 8 plan, section 5: owner rows are never edited. Reuses slice 7's function; deletes stay allowed.
            migrationBuilder.Sql(
                "CREATE TRIGGER \"TR_OwnerPredictions_RejectUpdate\" BEFORE UPDATE ON \"OwnerPredictions\" "
                + "FOR EACH ROW EXECUTE FUNCTION format_predictor_reject_update();");
            migrationBuilder.Sql(
                "CREATE TRIGGER \"TR_OwnerPredictionScores_RejectUpdate\" BEFORE UPDATE ON \"OwnerPredictionScores\" "
                + "FOR EACH ROW EXECUTE FUNCTION format_predictor_reject_update();");
            migrationBuilder.Sql(
                "CREATE TRIGGER \"TR_OwnerChannelNotes_RejectUpdate\" BEFORE UPDATE ON \"OwnerChannelNotes\" "
                + "FOR EACH ROW EXECUTE FUNCTION format_predictor_reject_update();");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS \"TR_OwnerPredictions_RejectUpdate\" ON \"OwnerPredictions\";");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS \"TR_OwnerPredictionScores_RejectUpdate\" ON \"OwnerPredictionScores\";");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS \"TR_OwnerChannelNotes_RejectUpdate\" ON \"OwnerChannelNotes\";");

            migrationBuilder.DropTable(
                name: "OwnerChannelNotes");

            migrationBuilder.DropTable(
                name: "OwnerPredictionScores");

            migrationBuilder.DropTable(
                name: "OwnerPredictions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_DiscoveryHits_FixtureIdPrefix",
                table: "DiscoveryHits");

            migrationBuilder.DropCheckConstraint(
                name: "CK_CohortVideos_FixtureIdPrefix",
                table: "CohortVideos");

            migrationBuilder.DropCheckConstraint(
                name: "CK_CohortChannels_FixtureIdPrefix",
                table: "CohortChannels");

            migrationBuilder.AddCheckConstraint(
                name: "CK_DiscoveryHits_FixtureIdPrefix",
                table: "DiscoveryHits",
                sql: "\"Source\" <> 1 OR left(\"ChannelId\", 8) = 'FIXTURE_'");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CohortVideos_FixtureIdPrefix",
                table: "CohortVideos",
                sql: "\"Source\" <> 1 OR left(\"VideoId\", 8) = 'FIXTURE_'");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CohortChannels_FixtureIdPrefix",
                table: "CohortChannels",
                sql: "\"Source\" <> 1 OR left(\"ChannelId\", 8) = 'FIXTURE_'");
        }
    }
}
