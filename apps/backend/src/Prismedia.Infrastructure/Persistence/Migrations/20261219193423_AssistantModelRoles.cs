using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Prismedia.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AssistantModelRoles : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "assistant_model_assignments",
                columns: table => new
                {
                    role = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    provider_id = table.Column<Guid>(type: "uuid", nullable: false),
                    model = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    reasoning_effort = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    max_output_tokens = table.Column<int>(type: "integer", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_assistant_model_assignments", x => x.role);
                    table.ForeignKey(
                        name: "FK_assistant_model_assignments_assistant_providers_provider_id",
                        column: x => x.provider_id,
                        principalTable: "assistant_providers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_assistant_model_assignments_provider_id",
                table: "assistant_model_assignments",
                column: "provider_id");

            // Carry the model each provider used into the new per-role choices: the default provider's
            // model becomes the chat choice and its vision model, if any, the vision choice.
            migrationBuilder.Sql("""
                INSERT INTO assistant_model_assignments (role, provider_id, model, updated_at)
                SELECT 'chat', id, model, now() FROM (
                    SELECT id, model FROM assistant_providers ORDER BY is_default DESC, created_at LIMIT 1) chosen
                WHERE model <> '';
                INSERT INTO assistant_model_assignments (role, provider_id, model, updated_at)
                SELECT 'vision', id, vision_model, now() FROM (
                    SELECT id, vision_model FROM assistant_providers ORDER BY is_default DESC, created_at LIMIT 1) chosen
                WHERE vision_model IS NOT NULL AND vision_model <> '';
                """);

            migrationBuilder.DropColumn(
                name: "is_default",
                table: "assistant_providers");

            migrationBuilder.DropColumn(
                name: "model",
                table: "assistant_providers");

            migrationBuilder.DropColumn(
                name: "vision_model",
                table: "assistant_providers");

        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "assistant_model_assignments");

            migrationBuilder.AddColumn<bool>(
                name: "is_default",
                table: "assistant_providers",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "model",
                table: "assistant_providers",
                type: "character varying(200)",
                maxLength: 200,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "vision_model",
                table: "assistant_providers",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);
        }
    }
}
