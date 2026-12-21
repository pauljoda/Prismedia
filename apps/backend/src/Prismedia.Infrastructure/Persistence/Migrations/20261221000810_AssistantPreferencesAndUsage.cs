using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Prismedia.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AssistantPreferencesAndUsage : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "assistant_calls",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    connection = table.Column<string>(type: "text", nullable: false),
                    model = table.Column<string>(type: "text", nullable: false),
                    role = table.Column<string>(type: "text", nullable: false),
                    automation = table.Column<bool>(type: "boolean", nullable: false),
                    plan = table.Column<bool>(type: "boolean", nullable: false),
                    input_tokens = table.Column<long>(type: "bigint", nullable: false),
                    output_tokens = table.Column<long>(type: "bigint", nullable: false),
                    estimated_usd = table.Column<decimal>(type: "numeric", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_assistant_calls", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "assistant_limits",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false),
                    daily_calls = table.Column<int>(type: "integer", nullable: true),
                    monthly_calls = table.Column<int>(type: "integer", nullable: true),
                    daily_automation_calls = table.Column<int>(type: "integer", nullable: true),
                    daily_usd = table.Column<decimal>(type: "numeric", nullable: true),
                    monthly_usd = table.Column<decimal>(type: "numeric", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_assistant_limits", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "assistant_preferences",
                columns: table => new
                {
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    chat = table.Column<string>(type: "text", nullable: true),
                    upgrade = table.Column<string>(type: "text", nullable: true),
                    show_activity = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_assistant_preferences", x => x.user_id);
                    table.ForeignKey(
                        name: "FK_assistant_preferences_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_assistant_calls_at",
                table: "assistant_calls",
                column: "at");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "assistant_calls");

            migrationBuilder.DropTable(
                name: "assistant_limits");

            migrationBuilder.DropTable(
                name: "assistant_preferences");
        }
    }
}
