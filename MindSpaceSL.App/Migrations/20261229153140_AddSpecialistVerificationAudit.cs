using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace MindSpaceSL.App.Migrations
{
    /// <inheritdoc />
    public partial class AddSpecialistVerificationAudit : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "VerificationEvidenceReference",
                table: "ProfessionalProfiles",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "VerificationReviewedByUserId",
                table: "ProfessionalProfiles",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "VerificationReviewedUtc",
                table: "ProfessionalProfiles",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ProfessionalVerificationReviews",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ProfessionalProfileId = table.Column<int>(type: "integer", nullable: false),
                    ReviewerUserId = table.Column<string>(type: "text", nullable: false),
                    Status = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    EvidenceReference = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    ReviewedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProfessionalVerificationReviews", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ProfessionalVerificationReviews_ProfessionalProfiles_Profes~",
                        column: x => x.ProfessionalProfileId,
                        principalTable: "ProfessionalProfiles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ProfessionalVerificationReviews_ProfessionalProfileId_Revie~",
                table: "ProfessionalVerificationReviews",
                columns: new[] { "ProfessionalProfileId", "ReviewedUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ProfessionalVerificationReviews");

            migrationBuilder.DropColumn(
                name: "VerificationEvidenceReference",
                table: "ProfessionalProfiles");

            migrationBuilder.DropColumn(
                name: "VerificationReviewedByUserId",
                table: "ProfessionalProfiles");

            migrationBuilder.DropColumn(
                name: "VerificationReviewedUtc",
                table: "ProfessionalProfiles");
        }
    }
}
