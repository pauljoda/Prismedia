using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Prismedia.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ExpandMetadataCoverage : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "additions",
                table: "assistant_metadata_reviews",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "coverage",
                table: "assistant_metadata_reviews",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "coverage",
                table: "assistant_metadata_monitor",
                type: "integer",
                nullable: false,
                defaultValue: 0);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "additions",
                table: "assistant_metadata_reviews");

            migrationBuilder.DropColumn(
                name: "coverage",
                table: "assistant_metadata_reviews");

            migrationBuilder.DropColumn(
                name: "coverage",
                table: "assistant_metadata_monitor");
        }
    }
}
