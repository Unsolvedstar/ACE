using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AcmeHR.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddIncidentHistoryAndKpiSigners : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "BlastingEngineerSignedByEmployeeId",
                table: "KpiAppraisals",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "BlastingOfficerSignedByEmployeeId",
                table: "KpiAppraisals",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "IncidentReviewSteps",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    IncidentReportId = table.Column<Guid>(type: "uuid", nullable: false),
                    Status = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    ReviewerId = table.Column<Guid>(type: "uuid", nullable: false),
                    ReviewedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_IncidentReviewSteps", x => x.Id);
                    table.ForeignKey(
                        name: "FK_IncidentReviewSteps_IncidentReports_IncidentReportId",
                        column: x => x.IncidentReportId,
                        principalTable: "IncidentReports",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_IncidentReviewSteps_IncidentReportId",
                table: "IncidentReviewSteps",
                column: "IncidentReportId");

            // Incidents reviewed before this table existed only kept their latest step, so that is
            // the one that can be carried over. Notes that were already overwritten can't be recovered.
            migrationBuilder.Sql(
                """
                INSERT INTO "IncidentReviewSteps" ("Id", "IncidentReportId", "Status", "ReviewerId", "ReviewedAtUtc", "Notes")
                SELECT gen_random_uuid(), "Id", "Status", "ReviewerId", "ReviewedAtUtc", "ReviewNotes"
                FROM "IncidentReports"
                WHERE "ReviewerId" IS NOT NULL AND "ReviewedAtUtc" IS NOT NULL;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "IncidentReviewSteps");

            migrationBuilder.DropColumn(
                name: "BlastingEngineerSignedByEmployeeId",
                table: "KpiAppraisals");

            migrationBuilder.DropColumn(
                name: "BlastingOfficerSignedByEmployeeId",
                table: "KpiAppraisals");
        }
    }
}
