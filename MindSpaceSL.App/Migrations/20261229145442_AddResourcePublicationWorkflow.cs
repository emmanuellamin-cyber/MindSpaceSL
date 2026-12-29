using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MindSpaceSL.App.Migrations
{
    /// <inheritdoc />
    public partial class AddResourcePublicationWorkflow : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CreatedByUserId",
                table: "Resources",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "CreatedUtc",
                table: "Resources",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsPublished",
                table: "Resources",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<string>(
                name: "UpdatedByUserId",
                table: "Resources",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "UpdatedUtc",
                table: "Resources",
                type: "timestamp with time zone",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CreatedByUserId",
                table: "Resources");

            migrationBuilder.DropColumn(
                name: "CreatedUtc",
                table: "Resources");

            migrationBuilder.DropColumn(
                name: "IsPublished",
                table: "Resources");

            migrationBuilder.DropColumn(
                name: "UpdatedByUserId",
                table: "Resources");

            migrationBuilder.DropColumn(
                name: "UpdatedUtc",
                table: "Resources");
        }
    }
}
