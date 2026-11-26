using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ITKnowledgeBase.Migrations
{
    /// <summary>
    /// Report became TaskReport ("Tasks and Reports"). EF would drop and recreate the table, which loses
    /// every row, so this renames it in place and rewrites the stored type key everywhere it is kept.
    /// Cross-links store one row per pair in a fixed order (compared as "Type:id"), and "TaskReport"
    /// sorts differently from "Report", so those rows are re-ordered too.
    /// </summary>
    public partial class RenameReportToTaskReport : Migration
    {
        // (table, column) pairs that hold a content type name.
        private static readonly (string Table, string Column)[] TypeColumns =
        {
            ("ActivityLogs", "EntityType"),
            ("Attachments", "OwnerType"),
            ("Comments", "ItemType"),
            ("ContentEmbeddings", "EntityType"),
            ("Favorites", "ItemType"),
            ("Links", "FromType"),
            ("Links", "ToType"),
            ("PendingChanges", "ChangeType"),
            ("PendingChanges", "TargetType"),
            ("Revisions", "EntityType"),
            ("UserListItems", "ItemType"),
        };

        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(name: "IX_Reports_Category", table: "Reports");
            migrationBuilder.DropIndex(name: "IX_Reports_ProjectId", table: "Reports");
            migrationBuilder.RenameTable(name: "Reports", newName: "TaskReports");
            migrationBuilder.CreateIndex(name: "IX_TaskReports_Category", table: "TaskReports", column: "Category");
            migrationBuilder.CreateIndex(name: "IX_TaskReports_ProjectId", table: "TaskReports", column: "ProjectId");

            Rewrite(migrationBuilder, "Report", "TaskReport");
            migrationBuilder.Sql(@"UPDATE ""Notifications"" SET ""Url"" = REPLACE(""Url"", '/Reports/', '/TaskReports/') WHERE ""Url"" LIKE '/Reports/%';");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(name: "IX_TaskReports_Category", table: "TaskReports");
            migrationBuilder.DropIndex(name: "IX_TaskReports_ProjectId", table: "TaskReports");
            migrationBuilder.RenameTable(name: "TaskReports", newName: "Reports");
            migrationBuilder.CreateIndex(name: "IX_Reports_Category", table: "Reports", column: "Category");
            migrationBuilder.CreateIndex(name: "IX_Reports_ProjectId", table: "Reports", column: "ProjectId");

            Rewrite(migrationBuilder, "TaskReport", "Report");
            migrationBuilder.Sql(@"UPDATE ""Notifications"" SET ""Url"" = REPLACE(""Url"", '/TaskReports/', '/Reports/') WHERE ""Url"" LIKE '/TaskReports/%';");
        }

        private static void Rewrite(MigrationBuilder mb, string from, string to)
        {
            foreach (var (table, column) in TypeColumns)
                mb.Sql($@"UPDATE ""{table}"" SET ""{column}"" = '{to}' WHERE ""{column}"" = '{from}';");

            // A queued link change carries the types inside its JSON payload.
            foreach (var key in new[] { "FromType", "ToType" })
                mb.Sql($@"UPDATE ""PendingChanges"" SET ""PayloadJson"" = REPLACE(""PayloadJson"", '""{key}"":""{from}""', '""{key}"":""{to}""') WHERE ""PayloadJson"" LIKE '%""{key}"":""{from}""%';");

            // Re-order each link so the pair is stored smaller-first, as LinkService.Normalize does.
            mb.Sql(@"UPDATE ""Links"" SET ""FromType"" = ""ToType"", ""FromId"" = ""ToId"", ""ToType"" = ""FromType"", ""ToId"" = ""FromId""
                     WHERE (""FromType"" || ':' || ""FromId"") > (""ToType"" || ':' || ""ToId"");");
        }
    }
}
