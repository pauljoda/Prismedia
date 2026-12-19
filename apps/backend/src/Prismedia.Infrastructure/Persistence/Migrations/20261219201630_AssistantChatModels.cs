using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Prismedia.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AssistantChatModels : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "model",
                table: "assistant_runs",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "reasoning_effort",
                table: "assistant_runs",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "model",
                table: "assistant_conversations",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "model_provider_id",
                table: "assistant_conversations",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "reasoning_effort",
                table: "assistant_conversations",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "assistant_chat_model_options",
                columns: table => new
                {
                    provider_id = table.Column<Guid>(type: "uuid", nullable: false),
                    model = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    sort = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_assistant_chat_model_options", x => new { x.provider_id, x.model });
                    table.ForeignKey(
                        name: "FK_assistant_chat_model_options_assistant_providers_provider_id",
                        column: x => x.provider_id,
                        principalTable: "assistant_providers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_assistant_conversations_model_provider_id",
                table: "assistant_conversations",
                column: "model_provider_id");

            migrationBuilder.AddForeignKey(
                name: "FK_assistant_conversations_assistant_providers_model_provider_~",
                table: "assistant_conversations",
                column: "model_provider_id",
                principalTable: "assistant_providers",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_assistant_conversations_assistant_providers_model_provider_~",
                table: "assistant_conversations");

            migrationBuilder.DropTable(
                name: "assistant_chat_model_options");

            migrationBuilder.DropIndex(
                name: "IX_assistant_conversations_model_provider_id",
                table: "assistant_conversations");

            migrationBuilder.DropColumn(
                name: "model",
                table: "assistant_runs");

            migrationBuilder.DropColumn(
                name: "reasoning_effort",
                table: "assistant_runs");

            migrationBuilder.DropColumn(
                name: "model",
                table: "assistant_conversations");

            migrationBuilder.DropColumn(
                name: "model_provider_id",
                table: "assistant_conversations");

            migrationBuilder.DropColumn(
                name: "reasoning_effort",
                table: "assistant_conversations");
        }
    }
}
