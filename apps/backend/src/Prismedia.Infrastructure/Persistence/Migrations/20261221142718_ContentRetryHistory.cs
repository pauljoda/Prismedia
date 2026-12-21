using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Prismedia.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ContentRetryHistory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropPrimaryKey(
                name: "PK_assistant_content_retries",
                table: "assistant_content_retries");

            migrationBuilder.AddColumn<bool>(
                name: "found",
                table: "assistant_content_retries",
                type: "boolean",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "new_releases",
                table: "assistant_content_retries",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "retry_after",
                table: "assistant_content_retries",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddPrimaryKey(
                name: "PK_assistant_content_retries",
                table: "assistant_content_retries",
                column: "attempt_id");

            migrationBuilder.CreateIndex(
                name: "IX_assistant_content_retries_entity_id_at",
                table: "assistant_content_retries",
                columns: new[] { "entity_id", "at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropPrimaryKey(
                name: "PK_assistant_content_retries",
                table: "assistant_content_retries");

            migrationBuilder.DropIndex(
                name: "IX_assistant_content_retries_entity_id_at",
                table: "assistant_content_retries");

            migrationBuilder.DropColumn(
                name: "found",
                table: "assistant_content_retries");

            migrationBuilder.DropColumn(
                name: "new_releases",
                table: "assistant_content_retries");

            migrationBuilder.DropColumn(
                name: "retry_after",
                table: "assistant_content_retries");

            // The previous schema retained only the latest receipt for each work.
            migrationBuilder.Sql("""
                DELETE FROM assistant_content_retries older USING assistant_content_retries newer
                WHERE older.entity_id = newer.entity_id AND (older.at, older.attempt_id) < (newer.at, newer.attempt_id);
                """);
            migrationBuilder.AddPrimaryKey(
                name: "PK_assistant_content_retries",
                table: "assistant_content_retries",
                column: "entity_id");
        }
    }
}
