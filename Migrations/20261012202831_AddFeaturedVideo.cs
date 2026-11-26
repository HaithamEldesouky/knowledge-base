using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ITKnowledgeBase.Migrations
{
    /// <inheritdoc />
    public partial class AddFeaturedVideo : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "VideoCaptionsUrl",
                table: "RoadmapItems",
                type: "TEXT",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "VideoDurationSeconds",
                table: "RoadmapItems",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "VideoTranscript",
                table: "RoadmapItems",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "VideoUrl",
                table: "RoadmapItems",
                type: "TEXT",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "VideoCaptionsUrl",
                table: "Projects",
                type: "TEXT",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "VideoDurationSeconds",
                table: "Projects",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "VideoTranscript",
                table: "Projects",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "VideoUrl",
                table: "Projects",
                type: "TEXT",
                maxLength: 1000,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "VideoCaptionsUrl",
                table: "RoadmapItems");

            migrationBuilder.DropColumn(
                name: "VideoDurationSeconds",
                table: "RoadmapItems");

            migrationBuilder.DropColumn(
                name: "VideoTranscript",
                table: "RoadmapItems");

            migrationBuilder.DropColumn(
                name: "VideoUrl",
                table: "RoadmapItems");

            migrationBuilder.DropColumn(
                name: "VideoCaptionsUrl",
                table: "Projects");

            migrationBuilder.DropColumn(
                name: "VideoDurationSeconds",
                table: "Projects");

            migrationBuilder.DropColumn(
                name: "VideoTranscript",
                table: "Projects");

            migrationBuilder.DropColumn(
                name: "VideoUrl",
                table: "Projects");
        }
    }
}
