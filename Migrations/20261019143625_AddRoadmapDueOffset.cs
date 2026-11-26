using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ITKnowledgeBase.Migrations
{
    /// <inheritdoc />
    public partial class AddRoadmapDueOffset : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "DueOffsetDays",
                table: "RoadmapItems",
                type: "INTEGER",
                nullable: true);

            // Give the starter template (as seeded) its deadlines; any step an admin added or re-ordered is left for them to set.
            migrationBuilder.Sql(@"UPDATE ""RoadmapItems"" SET ""DueOffsetDays"" = CASE ""SortOrder""
                    WHEN 10 THEN 2 WHEN 20 THEN 3 WHEN 30 THEN 5 WHEN 40 THEN 7
                    WHEN 50 THEN 10 WHEN 60 THEN 12 WHEN 70 THEN 14 WHEN 80 THEN 21 WHEN 90 THEN 28 END
                WHERE ""NewcomerUsername"" IS NULL AND ""DueOffsetDays"" IS NULL
                  AND ((""Stage"" = 'Foundations' AND ""SortOrder"" IN (10, 20, 30, 40))
                    OR (""Stage"" = 'Core systems' AND ""SortOrder"" IN (50, 60, 70))
                    OR (""Stage"" = 'Our tooling' AND ""SortOrder"" IN (80, 90)));");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "DueOffsetDays",
                table: "RoadmapItems");
        }
    }
}
