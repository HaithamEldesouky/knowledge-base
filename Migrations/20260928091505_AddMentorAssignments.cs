using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ITKnowledgeBase.Migrations
{
    /// <inheritdoc />
    public partial class AddMentorAssignments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "MentorAssignments",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    MentorUsername = table.Column<string>(type: "TEXT", maxLength: 80, nullable: false),
                    NewcomerUsername = table.Column<string>(type: "TEXT", maxLength: 80, nullable: false),
                    AssignedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    NotifiedStepIds = table.Column<string>(type: "TEXT", maxLength: 2000, nullable: false),
                    HandoverEmailedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    HandoverConfirmedAt = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MentorAssignments", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_MentorAssignments_MentorUsername",
                table: "MentorAssignments",
                column: "MentorUsername");

            migrationBuilder.CreateIndex(
                name: "IX_MentorAssignments_NewcomerUsername",
                table: "MentorAssignments",
                column: "NewcomerUsername",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "MentorAssignments");
        }
    }
}
