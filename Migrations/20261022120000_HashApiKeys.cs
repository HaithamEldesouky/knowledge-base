using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ITKnowledgeBase.Migrations
{
    /// <inheritdoc />
    public partial class HashApiKeys : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "KeyHash",
                table: "ApiKeys",
                type: "TEXT",
                maxLength: 64,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "KeyHash",
                table: "ApiKeys");
        }
    }
}
