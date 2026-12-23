using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PBA.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddFormatPredictorResults : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "NextEvaluationAt",
                table: "CohortChannels");

            migrationBuilder.AddColumn<double>(
                name: "UploadsPerWeekAtEnrolment",
                table: "CohortChannels",
                type: "double precision",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "UploadsSeenAtEnrolment",
                table: "CohortChannels",
                type: "integer",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "UploadsPerWeekAtEnrolment",
                table: "CohortChannels");

            migrationBuilder.DropColumn(
                name: "UploadsSeenAtEnrolment",
                table: "CohortChannels");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "NextEvaluationAt",
                table: "CohortChannels",
                type: "timestamp with time zone",
                nullable: true);
        }
    }
}
