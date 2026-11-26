using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ITKnowledgeBase.Migrations
{
    /// <inheritdoc />
    public partial class AddRevisionSavedBy : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "SavedAt",
                table: "Revisions",
                type: "TEXT",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified));

            migrationBuilder.AddColumn<string>(
                name: "SavedBy",
                table: "Revisions",
                type: "TEXT",
                nullable: true);

            // Existing rows only know who replaced each snapshot (EditedBy). The snapshot's own
            // author is whoever made the previous revision's edit; for the oldest revision it is
            // the item's creator. The item may be gone, so fall back to the edit time itself.
            migrationBuilder.Sql(@"
UPDATE Revisions SET
  SavedBy = CASE WHEN EXISTS (SELECT 1 FROM Revisions p WHERE p.EntityType = Revisions.EntityType AND p.EntityId = Revisions.EntityId AND p.Id < Revisions.Id)
    THEN (SELECT p.EditedBy FROM Revisions p WHERE p.EntityType = Revisions.EntityType AND p.EntityId = Revisions.EntityId AND p.Id < Revisions.Id ORDER BY p.Id DESC LIMIT 1)
    ELSE CASE EntityType
      WHEN 'Project' THEN (SELECT CreatedBy FROM Projects WHERE Id = Revisions.EntityId)
      WHEN 'Solution' THEN (SELECT CreatedBy FROM Solutions WHERE Id = Revisions.EntityId)
      WHEN 'Script' THEN (SELECT CreatedBy FROM Scripts WHERE Id = Revisions.EntityId)
      WHEN 'Report' THEN (SELECT CreatedBy FROM Reports WHERE Id = Revisions.EntityId)
    END
  END,
  SavedAt = COALESCE(
    (SELECT p.EditedAt FROM Revisions p WHERE p.EntityType = Revisions.EntityType AND p.EntityId = Revisions.EntityId AND p.Id < Revisions.Id ORDER BY p.Id DESC LIMIT 1),
    CASE EntityType
      WHEN 'Project' THEN (SELECT CreatedAt FROM Projects WHERE Id = Revisions.EntityId)
      WHEN 'Solution' THEN (SELECT CreatedAt FROM Solutions WHERE Id = Revisions.EntityId)
      WHEN 'Script' THEN (SELECT CreatedAt FROM Scripts WHERE Id = Revisions.EntityId)
      WHEN 'Report' THEN (SELECT CreatedAt FROM Reports WHERE Id = Revisions.EntityId)
    END,
    EditedAt);");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "SavedAt",
                table: "Revisions");

            migrationBuilder.DropColumn(
                name: "SavedBy",
                table: "Revisions");
        }
    }
}
