using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Prismedia.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SeriesOptimization : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "assistant_episode_upgrades",
                columns: table => new
                {
                    child_id = table.Column<Guid>(type: "uuid", nullable: false),
                    parent_id = table.Column<Guid>(type: "uuid", nullable: false),
                    series_id = table.Column<Guid>(type: "uuid", nullable: false),
                    episode_id = table.Column<Guid>(type: "uuid", nullable: false),
                    revision = table.Column<Guid>(type: "uuid", nullable: false),
                    title = table.Column<string>(type: "text", nullable: false),
                    release = table.Column<string>(type: "text", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    installed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    restored_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    expired_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    receipt = table.Column<string>(type: "jsonb", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_assistant_episode_upgrades", x => x.child_id);
                });

            migrationBuilder.CreateTable(
                name: "assistant_series_optimizations",
                columns: table => new
                {
                    series_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    enabled = table.Column<bool>(type: "boolean", nullable: false),
                    preferences = table.Column<string>(type: "jsonb", nullable: false),
                    revision = table.Column<Guid>(type: "uuid", nullable: false),
                    resting = table.Column<bool>(type: "boolean", nullable: false),
                    known_episodes = table.Column<Guid[]>(type: "uuid[]", nullable: false),
                    hide_nsfw = table.Column<bool>(type: "boolean", nullable: false),
                    next_check = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    lease_id = table.Column<Guid>(type: "uuid", nullable: true),
                    lease_until = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    cursor = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_assistant_series_optimizations", x => x.series_id);
                    table.ForeignKey(
                        name: "FK_assistant_series_optimizations_entities_series_id",
                        column: x => x.series_id,
                        principalTable: "entities",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_assistant_series_optimizations_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "assistant_series_optimization_events",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    series_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    description = table.Column<string>(type: "text", nullable: false),
                    report_json = table.Column<string>(type: "jsonb", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_assistant_series_optimization_events", x => x.id);
                    table.ForeignKey(
                        name: "FK_assistant_series_optimization_events_assistant_series_optim~",
                        column: x => x.series_id,
                        principalTable: "assistant_series_optimizations",
                        principalColumn: "series_id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_assistant_episode_upgrades_installed_at",
                table: "assistant_episode_upgrades",
                column: "installed_at");

            migrationBuilder.CreateIndex(
                name: "IX_assistant_episode_upgrades_series_id_created_at",
                table: "assistant_episode_upgrades",
                columns: new[] { "series_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "IX_assistant_series_optimization_events_series_id_at",
                table: "assistant_series_optimization_events",
                columns: new[] { "series_id", "at" });

            migrationBuilder.CreateIndex(
                name: "IX_assistant_series_optimizations_enabled_next_check",
                table: "assistant_series_optimizations",
                columns: new[] { "enabled", "next_check" });

            migrationBuilder.CreateIndex(
                name: "IX_assistant_series_optimizations_user_id",
                table: "assistant_series_optimizations",
                column: "user_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "assistant_episode_upgrades");

            migrationBuilder.DropTable(
                name: "assistant_series_optimization_events");

            migrationBuilder.DropTable(
                name: "assistant_series_optimizations");
        }
    }
}
