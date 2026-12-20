using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Prismedia.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PersonalChatGpt : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "allow_automation",
                table: "assistant_providers",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<Guid>(
                name: "owner_user_id",
                table: "assistant_providers",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_assistant_providers_owner_user_id_kind",
                table: "assistant_providers",
                columns: new[] { "owner_user_id", "kind" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_assistant_providers_owner_user_id_kind",
                table: "assistant_providers");

            migrationBuilder.DropColumn(
                name: "allow_automation",
                table: "assistant_providers");

            migrationBuilder.DropColumn(
                name: "owner_user_id",
                table: "assistant_providers");
        }
    }
}
