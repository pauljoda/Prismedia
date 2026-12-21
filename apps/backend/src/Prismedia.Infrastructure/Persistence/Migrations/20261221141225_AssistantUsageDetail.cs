using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Prismedia.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AssistantUsageDetail : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "daily_automation_tokens",
                table: "assistant_limits",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "weekly_plan_automation_calls",
                table: "assistant_limits",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "conversation_id",
                table: "assistant_calls",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "work",
                table: "assistant_calls",
                type: "text",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_assistant_calls_conversation_id",
                table: "assistant_calls",
                column: "conversation_id");

            migrationBuilder.AddForeignKey(
                name: "FK_assistant_calls_assistant_conversations_conversation_id",
                table: "assistant_calls",
                column: "conversation_id",
                principalTable: "assistant_conversations",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_assistant_calls_assistant_conversations_conversation_id",
                table: "assistant_calls");

            migrationBuilder.DropIndex(
                name: "IX_assistant_calls_conversation_id",
                table: "assistant_calls");

            migrationBuilder.DropColumn(
                name: "daily_automation_tokens",
                table: "assistant_limits");

            migrationBuilder.DropColumn(
                name: "weekly_plan_automation_calls",
                table: "assistant_limits");

            migrationBuilder.DropColumn(
                name: "conversation_id",
                table: "assistant_calls");

            migrationBuilder.DropColumn(
                name: "work",
                table: "assistant_calls");
        }
    }
}
