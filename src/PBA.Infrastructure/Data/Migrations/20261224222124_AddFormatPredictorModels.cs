using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PBA.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddFormatPredictorModels : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "FormatModelFreezes",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    FrozenAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    OutcomeSettingsJson = table.Column<string>(type: "jsonb", nullable: false),
                    OutcomeSettingsHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    RangeTail = table.Column<double>(type: "double precision", nullable: false),
                    AcceptedLabellerVersions = table.Column<string>(type: "jsonb", nullable: false),
                    FormatIds = table.Column<string>(type: "jsonb", nullable: false),
                    SlotsPerFormat = table.Column<int>(type: "integer", nullable: false),
                    TestCloseBy = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    GraceDays = table.Column<int>(type: "integer", nullable: false),
                    TrainingChannels = table.Column<int>(type: "integer", nullable: false),
                    Epoch = table.Column<DateOnly>(type: "date", nullable: true),
                    Source = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FormatModelFreezes", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ModelFeatureSnapshots",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CohortChannelId = table.Column<Guid>(type: "uuid", nullable: false),
                    Model = table.Column<int>(type: "integer", nullable: false),
                    AsOfAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    WrittenAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    IsLate = table.Column<bool>(type: "boolean", nullable: false),
                    FeaturesJson = table.Column<string>(type: "jsonb", nullable: false),
                    Source = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ModelFeatureSnapshots", x => x.Id);
                    table.CheckConstraint("CK_ModelFeatureSnapshots_ModelIsAOrB", "\"Model\" IN (2, 3)");
                    table.ForeignKey(
                        name: "FK_ModelFeatureSnapshots_CohortChannels_CohortChannelId",
                        column: x => x.CohortChannelId,
                        principalTable: "CohortChannels",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "FormatModelVerdicts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    FreezeId = table.Column<Guid>(type: "uuid", nullable: false),
                    TestClosedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CloseReason = table.Column<int>(type: "integer", nullable: false),
                    ScoredAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ModelA = table.Column<int>(type: "integer", nullable: false),
                    ModelB = table.Column<int>(type: "integer", nullable: false),
                    TestChannels = table.Column<int>(type: "integer", nullable: false),
                    ScoredChannels = table.Column<int>(type: "integer", nullable: false),
                    FiguresJson = table.Column<string>(type: "jsonb", nullable: false),
                    OutcomeSettingsHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Source = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FormatModelVerdicts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_FormatModelVerdicts_FormatModelFreezes_FreezeId",
                        column: x => x.FreezeId,
                        principalTable: "FormatModelFreezes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "FormatModelVersions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    FreezeId = table.Column<Guid>(type: "uuid", nullable: false),
                    Kind = table.Column<int>(type: "integer", nullable: false),
                    Level = table.Column<long>(type: "bigint", nullable: false),
                    TrainingChannels = table.Column<int>(type: "integer", nullable: false),
                    TrainingSuccesses = table.Column<int>(type: "integer", nullable: false),
                    FeatureSetVersion = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Seed = table.Column<int>(type: "integer", nullable: false),
                    Penalty = table.Column<double>(type: "double precision", nullable: true),
                    ModelJson = table.Column<string>(type: "jsonb", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Source = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FormatModelVersions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_FormatModelVersions_FormatModelFreezes_FreezeId",
                        column: x => x.FreezeId,
                        principalTable: "FormatModelFreezes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "FormatVerdictChannels",
                columns: table => new
                {
                    VerdictId = table.Column<Guid>(type: "uuid", nullable: false),
                    CohortChannelId = table.Column<Guid>(type: "uuid", nullable: false),
                    Succeeded = table.Column<bool>(type: "boolean", nullable: false),
                    ScoredAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Source = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FormatVerdictChannels", x => new { x.VerdictId, x.CohortChannelId });
                    table.ForeignKey(
                        name: "FK_FormatVerdictChannels_CohortChannels_CohortChannelId",
                        column: x => x.CohortChannelId,
                        principalTable: "CohortChannels",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_FormatVerdictChannels_FormatModelVerdicts_VerdictId",
                        column: x => x.VerdictId,
                        principalTable: "FormatModelVerdicts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "FormatPredictions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    VersionId = table.Column<Guid>(type: "uuid", nullable: false),
                    CohortChannelId = table.Column<Guid>(type: "uuid", nullable: false),
                    SnapshotId = table.Column<Guid>(type: "uuid", nullable: false),
                    PredictedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    Probability = table.Column<double>(type: "double precision", nullable: false),
                    Source = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FormatPredictions", x => x.Id);
                    table.CheckConstraint("CK_FormatPredictions_ProbabilityInRange", "\"Probability\" >= 0 AND \"Probability\" <= 1");
                    table.ForeignKey(
                        name: "FK_FormatPredictions_CohortChannels_CohortChannelId",
                        column: x => x.CohortChannelId,
                        principalTable: "CohortChannels",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_FormatPredictions_FormatModelVersions_VersionId",
                        column: x => x.VersionId,
                        principalTable: "FormatModelVersions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_FormatPredictions_ModelFeatureSnapshots_SnapshotId",
                        column: x => x.SnapshotId,
                        principalTable: "ModelFeatureSnapshots",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_FormatModelFreezes_FrozenAt",
                table: "FormatModelFreezes",
                column: "FrozenAt");

            migrationBuilder.CreateIndex(
                name: "IX_FormatModelFreezes_Source",
                table: "FormatModelFreezes",
                column: "Source",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_FormatModelVerdicts_FreezeId",
                table: "FormatModelVerdicts",
                column: "FreezeId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_FormatModelVerdicts_ScoredAt",
                table: "FormatModelVerdicts",
                column: "ScoredAt");

            migrationBuilder.CreateIndex(
                name: "IX_FormatModelVersions_CreatedAt",
                table: "FormatModelVersions",
                column: "CreatedAt");

            migrationBuilder.CreateIndex(
                name: "IX_FormatModelVersions_FreezeId_Kind_Level",
                table: "FormatModelVersions",
                columns: new[] { "FreezeId", "Kind", "Level" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_FormatPredictions_CohortChannelId",
                table: "FormatPredictions",
                column: "CohortChannelId");

            migrationBuilder.CreateIndex(
                name: "IX_FormatPredictions_PredictedAt",
                table: "FormatPredictions",
                column: "PredictedAt");

            migrationBuilder.CreateIndex(
                name: "IX_FormatPredictions_SnapshotId",
                table: "FormatPredictions",
                column: "SnapshotId");

            migrationBuilder.CreateIndex(
                name: "IX_FormatPredictions_VersionId_CohortChannelId",
                table: "FormatPredictions",
                columns: new[] { "VersionId", "CohortChannelId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_FormatVerdictChannels_CohortChannelId",
                table: "FormatVerdictChannels",
                column: "CohortChannelId");

            migrationBuilder.CreateIndex(
                name: "IX_FormatVerdictChannels_ScoredAt",
                table: "FormatVerdictChannels",
                column: "ScoredAt");

            migrationBuilder.CreateIndex(
                name: "IX_ModelFeatureSnapshots_CohortChannelId_Model",
                table: "ModelFeatureSnapshots",
                columns: new[] { "CohortChannelId", "Model" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ModelFeatureSnapshots_Source",
                table: "ModelFeatureSnapshots",
                column: "Source");

            migrationBuilder.CreateIndex(
                name: "IX_ModelFeatureSnapshots_WrittenAt",
                table: "ModelFeatureSnapshots",
                column: "WrittenAt");

            // Slice 7 plan 4.2: these rows are never edited. Deletes stay allowed, so retention's cascades work.
            migrationBuilder.Sql("""
                CREATE FUNCTION format_predictor_reject_update() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    RAISE EXCEPTION '% rows are never edited once saved (slice 7 plan 4.2)', TG_TABLE_NAME;
                END;
                $$;
                """);
            migrationBuilder.Sql(
                "CREATE TRIGGER \"TR_ModelFeatureSnapshots_RejectUpdate\" BEFORE UPDATE ON \"ModelFeatureSnapshots\" "
                + "FOR EACH ROW EXECUTE FUNCTION format_predictor_reject_update();");
            migrationBuilder.Sql(
                "CREATE TRIGGER \"TR_FormatModelFreezes_RejectUpdate\" BEFORE UPDATE ON \"FormatModelFreezes\" "
                + "FOR EACH ROW EXECUTE FUNCTION format_predictor_reject_update();");
            migrationBuilder.Sql(
                "CREATE TRIGGER \"TR_FormatModelVersions_RejectUpdate\" BEFORE UPDATE ON \"FormatModelVersions\" "
                + "FOR EACH ROW EXECUTE FUNCTION format_predictor_reject_update();");
            migrationBuilder.Sql(
                "CREATE TRIGGER \"TR_FormatPredictions_RejectUpdate\" BEFORE UPDATE ON \"FormatPredictions\" "
                + "FOR EACH ROW EXECUTE FUNCTION format_predictor_reject_update();");
            migrationBuilder.Sql(
                "CREATE TRIGGER \"TR_FormatModelVerdicts_RejectUpdate\" BEFORE UPDATE ON \"FormatModelVerdicts\" "
                + "FOR EACH ROW EXECUTE FUNCTION format_predictor_reject_update();");
            migrationBuilder.Sql(
                "CREATE TRIGGER \"TR_FormatVerdictChannels_RejectUpdate\" BEFORE UPDATE ON \"FormatVerdictChannels\" "
                + "FOR EACH ROW EXECUTE FUNCTION format_predictor_reject_update();");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS \"TR_ModelFeatureSnapshots_RejectUpdate\" ON \"ModelFeatureSnapshots\";");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS \"TR_FormatModelFreezes_RejectUpdate\" ON \"FormatModelFreezes\";");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS \"TR_FormatModelVersions_RejectUpdate\" ON \"FormatModelVersions\";");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS \"TR_FormatPredictions_RejectUpdate\" ON \"FormatPredictions\";");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS \"TR_FormatModelVerdicts_RejectUpdate\" ON \"FormatModelVerdicts\";");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS \"TR_FormatVerdictChannels_RejectUpdate\" ON \"FormatVerdictChannels\";");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS format_predictor_reject_update();");

            migrationBuilder.DropTable(
                name: "FormatPredictions");

            migrationBuilder.DropTable(
                name: "FormatVerdictChannels");

            migrationBuilder.DropTable(
                name: "FormatModelVersions");

            migrationBuilder.DropTable(
                name: "ModelFeatureSnapshots");

            migrationBuilder.DropTable(
                name: "FormatModelVerdicts");

            migrationBuilder.DropTable(
                name: "FormatModelFreezes");
        }
    }
}
