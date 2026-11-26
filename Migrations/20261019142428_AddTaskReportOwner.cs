using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ITKnowledgeBase.Migrations
{
    /// <inheritdoc />
    public partial class AddTaskReportOwner : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "OwnerUsername",
                table: "TaskReports",
                type: "TEXT",
                maxLength: 80,
                nullable: true);

            // The owner is mandatory, so every existing item gets an explicit one. A task or report goes to the
            // account that created it (matched on login id or display name), else N/A. A project with no owner,
            // or whose owner's account no longer exists, becomes N/A (it stays editable by any editor, as before).
            migrationBuilder.Sql(@"UPDATE ""TaskReports"" SET ""OwnerUsername"" = COALESCE(
                (SELECT u.""Username"" FROM ""Users"" u
                 WHERE lower(u.""Username"") = lower(""TaskReports"".""CreatedBy"") OR lower(u.""DisplayName"") = lower(""TaskReports"".""CreatedBy"")
                 LIMIT 1), 'N/A');");
            migrationBuilder.Sql(@"UPDATE ""Projects"" SET ""OwnerUsername"" = 'N/A'
                WHERE ""OwnerUsername"" IS NULL OR trim(""OwnerUsername"") = ''
                   OR NOT EXISTS (SELECT 1 FROM ""Users"" u WHERE lower(u.""Username"") = lower(""Projects"".""OwnerUsername""));");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"UPDATE ""Projects"" SET ""OwnerUsername"" = NULL WHERE ""OwnerUsername"" = 'N/A';");

            migrationBuilder.DropColumn(
                name: "OwnerUsername",
                table: "TaskReports");
        }
    }
}
