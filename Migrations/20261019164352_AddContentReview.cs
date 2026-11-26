using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ITKnowledgeBase.Migrations
{
    /// <inheritdoc />
    public partial class AddContentReview : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "LastReviewedAt",
                table: "TaskReports",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "LastReviewedAt",
                table: "Solutions",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ReviewPeriodMonths",
                table: "Settings",
                type: "INTEGER",
                nullable: false,
                defaultValue: 3);

            migrationBuilder.AddColumn<DateTime>(
                name: "LastReviewedAt",
                table: "Scripts",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "LastReviewedAt",
                table: "Requests",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "LastReviewedAt",
                table: "Projects",
                type: "TEXT",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "LastReviewedAt",
                table: "TaskReports");

            migrationBuilder.DropColumn(
                name: "LastReviewedAt",
                table: "Solutions");

            migrationBuilder.DropColumn(
                name: "ReviewPeriodMonths",
                table: "Settings");

            migrationBuilder.DropColumn(
                name: "LastReviewedAt",
                table: "Scripts");

            migrationBuilder.DropColumn(
                name: "LastReviewedAt",
                table: "Requests");

            migrationBuilder.DropColumn(
                name: "LastReviewedAt",
                table: "Projects");
        }
    }
}
