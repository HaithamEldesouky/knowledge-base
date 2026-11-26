using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ITKnowledgeBase.Migrations
{
    /// <inheritdoc />
    public partial class AddUserCapabilities : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "CanDelete",
                table: "Users",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "CanRead",
                table: "Users",
                type: "INTEGER",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<bool>(
                name: "CanWrite",
                table: "Users",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "IsMentor",
                table: "Users",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            // Carry the existing accounts over: an admin keeps every right, an editor may read
            // and write (Delete becomes an explicit grant), and a viewer may read.
            migrationBuilder.Sql(
                "UPDATE Users SET CanRead = 1, CanWrite = 1, CanDelete = 1, IsMentor = 1 WHERE Role = 'Admin';");
            migrationBuilder.Sql(
                "UPDATE Users SET CanRead = 1, CanWrite = 1 WHERE Role = 'Editor';");
            migrationBuilder.Sql(
                "UPDATE Users SET CanRead = 1 WHERE Role = 'Viewer';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CanDelete",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "CanRead",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "CanWrite",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "IsMentor",
                table: "Users");
        }
    }
}
