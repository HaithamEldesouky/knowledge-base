using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ITKnowledgeBase.Migrations
{
    /// <inheritdoc />
    public partial class DropUnusedSemanticFlag : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "SemanticSearchEnabled",
                table: "Settings");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "SemanticSearchEnabled",
                table: "Settings",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);
        }
    }
}
