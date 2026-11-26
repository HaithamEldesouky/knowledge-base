using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ITKnowledgeBase.Migrations
{
    /// <inheritdoc />
    public partial class AddRoadmapItemContentHtml : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ContentHtml",
                table: "RoadmapItems",
                type: "TEXT",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ContentHtml",
                table: "RoadmapItems");
        }
    }
}
