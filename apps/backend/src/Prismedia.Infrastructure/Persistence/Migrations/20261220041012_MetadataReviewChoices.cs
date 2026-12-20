using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Prismedia.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class MetadataReviewChoices : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "collection_owner_id",
                table: "assistant_metadata_reviews",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "dismissed_at",
                table: "assistant_metadata_reviews",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "options",
                table: "assistant_metadata_reviews",
                type: "jsonb",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "collection_owner_id",
                table: "assistant_metadata_reviews");

            migrationBuilder.DropColumn(
                name: "dismissed_at",
                table: "assistant_metadata_reviews");

            migrationBuilder.DropColumn(
                name: "options",
                table: "assistant_metadata_reviews");
        }
    }
}
