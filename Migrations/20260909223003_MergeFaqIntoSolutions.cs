using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ITKnowledgeBase.Migrations
{
    /// <inheritdoc />
    public partial class MergeFaqIntoSolutions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Move existing FAQs into Solutions before dropping the table.
            // Skip any FAQ whose title already matches a Solution (dedupe, case-insensitive).
            migrationBuilder.Sql(@"
                INSERT INTO ""Solutions""
                    (""Title"", ""Category"", ""Summary"", ""ContentHtml"", ""Tags"", ""ViewCount"",
                     ""CreatedBy"", ""UpdatedBy"", ""CreatedAt"", ""UpdatedAt"", ""IsPublished"")
                SELECT f.""Title"", f.""Category"", f.""Summary"", f.""ContentHtml"", f.""Tags"", f.""ViewCount"",
                       f.""CreatedBy"", f.""UpdatedBy"", f.""CreatedAt"", f.""UpdatedAt"", f.""IsPublished""
                FROM ""Faqs"" f
                WHERE NOT EXISTS (
                    SELECT 1 FROM ""Solutions"" s
                    WHERE LOWER(TRIM(s.""Title"")) = LOWER(TRIM(f.""Title""))
                );");

            migrationBuilder.DropTable(
                name: "Faqs");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Faqs",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Category = table.Column<string>(type: "TEXT", maxLength: 80, nullable: false),
                    ContentHtml = table.Column<string>(type: "TEXT", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    CreatedBy = table.Column<string>(type: "TEXT", nullable: true),
                    IsPublished = table.Column<bool>(type: "INTEGER", nullable: false),
                    Summary = table.Column<string>(type: "TEXT", maxLength: 400, nullable: true),
                    Tags = table.Column<string>(type: "TEXT", maxLength: 300, nullable: true),
                    Title = table.Column<string>(type: "TEXT", maxLength: 300, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedBy = table.Column<string>(type: "TEXT", nullable: true),
                    ViewCount = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Faqs", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Faqs_Category",
                table: "Faqs",
                column: "Category");
        }
    }
}
