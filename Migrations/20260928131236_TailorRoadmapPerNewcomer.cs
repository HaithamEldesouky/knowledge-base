using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ITKnowledgeBase.Migrations
{
    /// <inheritdoc />
    public partial class TailorRoadmapPerNewcomer : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "NewcomerUsername",
                table: "RoadmapItems",
                type: "TEXT",
                maxLength: 80,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "TemplateItemId",
                table: "RoadmapItems",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_RoadmapItems_NewcomerUsername_TemplateItemId",
                table: "RoadmapItems",
                columns: new[] { "NewcomerUsername", "TemplateItemId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_RoadmapItems_NewcomerUsername_TemplateItemId",
                table: "RoadmapItems");

            migrationBuilder.DropColumn(
                name: "NewcomerUsername",
                table: "RoadmapItems");

            migrationBuilder.DropColumn(
                name: "TemplateItemId",
                table: "RoadmapItems");
        }
    }
}
