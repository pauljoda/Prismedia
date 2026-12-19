using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Prismedia.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAssistant : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "assistant_conversations",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    title = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_assistant_conversations", x => x.id);
                    table.ForeignKey(
                        name: "FK_assistant_conversations_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "assistant_providers",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    kind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    endpoint = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    model = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    vision_model = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    enabled = table.Column<bool>(type: "boolean", nullable: false),
                    is_default = table.Column<bool>(type: "boolean", nullable: false),
                    egress_json = table.Column<string>(type: "jsonb", nullable: false),
                    api_key_encrypted = table.Column<string>(type: "text", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_assistant_providers", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "subtitle_cue_indexes",
                columns: table => new
                {
                    subtitle_id = table.Column<Guid>(type: "uuid", nullable: false),
                    entity_id = table.Column<Guid>(type: "uuid", nullable: false),
                    source_length = table.Column<long>(type: "bigint", nullable: false),
                    source_modified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    cue_count = table.Column<int>(type: "integer", nullable: false),
                    unreadable = table.Column<bool>(type: "boolean", nullable: false),
                    indexed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_subtitle_cue_indexes", x => x.subtitle_id);
                    table.ForeignKey(
                        name: "FK_subtitle_cue_indexes_entity_subtitles_subtitle_id",
                        column: x => x.subtitle_id,
                        principalTable: "entity_subtitles",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "subtitle_cues",
                columns: table => new
                {
                    subtitle_id = table.Column<Guid>(type: "uuid", nullable: false),
                    ordinal = table.Column<int>(type: "integer", nullable: false),
                    entity_id = table.Column<Guid>(type: "uuid", nullable: false),
                    start_seconds = table.Column<double>(type: "double precision", nullable: false),
                    end_seconds = table.Column<double>(type: "double precision", nullable: false),
                    text = table.Column<string>(type: "text", nullable: false),
                    language = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_subtitle_cues", x => new { x.subtitle_id, x.ordinal });
                    table.ForeignKey(
                        name: "FK_subtitle_cues_entities_entity_id",
                        column: x => x.entity_id,
                        principalTable: "entities",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_subtitle_cues_entity_subtitles_subtitle_id",
                        column: x => x.subtitle_id,
                        principalTable: "entity_subtitles",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "assistant_messages",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    conversation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    role = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    text = table.Column<string>(type: "text", nullable: false),
                    run_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_assistant_messages", x => x.id);
                    table.ForeignKey(
                        name: "FK_assistant_messages_assistant_conversations_conversation_id",
                        column: x => x.conversation_id,
                        principalTable: "assistant_conversations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "assistant_runs",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    conversation_id = table.Column<Guid>(type: "uuid", nullable: true),
                    assistant_message_id = table.Column<Guid>(type: "uuid", nullable: false),
                    origin = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    prompt = table.Column<string>(type: "text", nullable: false),
                    context_entity_id = table.Column<Guid>(type: "uuid", nullable: true),
                    context_route = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    context_position_seconds = table.Column<double>(type: "double precision", nullable: true),
                    hide_nsfw = table.Column<bool>(type: "boolean", nullable: false),
                    provider_id = table.Column<Guid>(type: "uuid", nullable: true),
                    autonomy = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    budget_json = table.Column<string>(type: "jsonb", nullable: false),
                    cancel_requested = table.Column<bool>(type: "boolean", nullable: false),
                    claimed_by = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    heartbeat_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    error = table.Column<string>(type: "text", nullable: true),
                    model_calls = table.Column<int>(type: "integer", nullable: false),
                    tool_calls = table.Column<int>(type: "integer", nullable: false),
                    input_tokens = table.Column<long>(type: "bigint", nullable: false),
                    output_tokens = table.Column<long>(type: "bigint", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_assistant_runs", x => x.id);
                    table.ForeignKey(
                        name: "FK_assistant_runs_assistant_conversations_conversation_id",
                        column: x => x.conversation_id,
                        principalTable: "assistant_conversations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_assistant_runs_assistant_providers_provider_id",
                        column: x => x.provider_id,
                        principalTable: "assistant_providers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_assistant_runs_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "assistant_run_events",
                columns: table => new
                {
                    run_id = table.Column<Guid>(type: "uuid", nullable: false),
                    sequence = table.Column<long>(type: "bigint", nullable: false),
                    kind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    payload_json = table.Column<string>(type: "jsonb", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_assistant_run_events", x => new { x.run_id, x.sequence });
                    table.ForeignKey(
                        name: "FK_assistant_run_events_assistant_runs_run_id",
                        column: x => x.run_id,
                        principalTable: "assistant_runs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_assistant_conversations_user_id_updated_at",
                table: "assistant_conversations",
                columns: new[] { "user_id", "updated_at" });

            migrationBuilder.CreateIndex(
                name: "IX_assistant_messages_conversation_id_created_at",
                table: "assistant_messages",
                columns: new[] { "conversation_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "IX_assistant_runs_conversation_id",
                table: "assistant_runs",
                column: "conversation_id");

            migrationBuilder.CreateIndex(
                name: "IX_assistant_runs_provider_id",
                table: "assistant_runs",
                column: "provider_id");

            migrationBuilder.CreateIndex(
                name: "IX_assistant_runs_status_created_at",
                table: "assistant_runs",
                columns: new[] { "status", "created_at" });

            migrationBuilder.CreateIndex(
                name: "IX_assistant_runs_user_id",
                table: "assistant_runs",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "IX_subtitle_cues_entity_id_start_seconds",
                table: "subtitle_cues",
                columns: new[] { "entity_id", "start_seconds" });

            // Full-text search over subtitle cues (English tracks are stemmed), overviews and titles.
            // The cue vector is a stored generated column read only by raw queries, so it is not in the EF model.
            migrationBuilder.Sql("ALTER TABLE subtitle_cues ADD COLUMN search tsvector GENERATED ALWAYS AS (to_tsvector(CASE WHEN language ILIKE 'en%' OR language = '' OR language = 'und' THEN 'english'::regconfig ELSE 'simple'::regconfig END, text)) STORED;");
            migrationBuilder.Sql("CREATE INDEX ix_subtitle_cues_search ON subtitle_cues USING gin (search);");
            migrationBuilder.Sql("CREATE INDEX IF NOT EXISTS ix_entity_descriptions_search_english ON entity_descriptions USING gin (to_tsvector('english', value));");
            migrationBuilder.Sql("CREATE INDEX IF NOT EXISTS ix_entities_title_search_english ON entities USING gin (to_tsvector('english', title));");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP INDEX IF EXISTS ix_entities_title_search_english;");
            migrationBuilder.Sql("DROP INDEX IF EXISTS ix_entity_descriptions_search_english;");
            migrationBuilder.DropTable(
                name: "assistant_messages");

            migrationBuilder.DropTable(
                name: "assistant_run_events");

            migrationBuilder.DropTable(
                name: "subtitle_cue_indexes");

            migrationBuilder.DropTable(
                name: "subtitle_cues");

            migrationBuilder.DropTable(
                name: "assistant_runs");

            migrationBuilder.DropTable(
                name: "assistant_conversations");

            migrationBuilder.DropTable(
                name: "assistant_providers");
        }
    }
}
