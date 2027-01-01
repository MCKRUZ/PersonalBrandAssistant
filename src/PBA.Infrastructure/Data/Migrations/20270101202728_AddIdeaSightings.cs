using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PBA.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddIdeaSightings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "HeardAt",
                table: "Ideas",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "IdeaSightings",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    IdeaId = table.Column<Guid>(type: "uuid", nullable: false),
                    IdeaSourceId = table.Column<Guid>(type: "uuid", nullable: true),
                    ReporterKey = table.Column<string>(type: "character varying(250)", maxLength: 250, nullable: false),
                    ReporterName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Url = table.Column<string>(type: "text", nullable: true),
                    PublishedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    SeenAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_IdeaSightings", x => x.Id);
                    table.ForeignKey(
                        name: "FK_IdeaSightings_IdeaSources_IdeaSourceId",
                        column: x => x.IdeaSourceId,
                        principalTable: "IdeaSources",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_IdeaSightings_Ideas_IdeaId",
                        column: x => x.IdeaId,
                        principalTable: "Ideas",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_IdeaSightings_IdeaId_ReporterKey",
                table: "IdeaSightings",
                columns: new[] { "IdeaId", "ReporterKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_IdeaSightings_IdeaSourceId",
                table: "IdeaSightings",
                column: "IdeaSourceId");

            migrationBuilder.CreateIndex(
                name: "IX_IdeaSightings_SeenAt",
                table: "IdeaSightings",
                column: "SeenAt");

            // Stories already stored get the one sighting we can still prove: their own reporter. Without it, the
            // next poll would record every story still in a feed as first seen today. EmbeddedAt is the closest
            // record of arrival; the key must match StoryReporter.
            migrationBuilder.Sql("""
                INSERT INTO "IdeaSightings"
                    ("Id", "IdeaId", "IdeaSourceId", "ReporterKey", "ReporterName", "Url", "PublishedAt", "SeenAt")
                SELECT gen_random_uuid(), i."Id", i."IdeaSourceId",
                       CASE WHEN i."IdeaSourceId" IS NULL
                            THEN 'sender:' || lower(trim(i."SourceName"))
                            ELSE 'feed:' || i."IdeaSourceId" END,
                       i."SourceName", i."Url", i."DetectedAt", COALESCE(i."EmbeddedAt", i."DetectedAt")
                FROM "Ideas" i;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "IdeaSightings");

            migrationBuilder.DropColumn(
                name: "HeardAt",
                table: "Ideas");
        }
    }
}
