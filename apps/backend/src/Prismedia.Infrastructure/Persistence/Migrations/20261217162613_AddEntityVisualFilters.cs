using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Prismedia.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddEntityVisualFilters : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "entity_visual_filters",
                columns: table => new
                {
                    entity_id = table.Column<Guid>(type: "uuid", nullable: false),
                    shadows = table.Column<int>(type: "integer", nullable: false),
                    brightness = table.Column<int>(type: "integer", nullable: false),
                    contrast = table.Column<int>(type: "integer", nullable: false),
                    saturation = table.Column<int>(type: "integer", nullable: false),
                    warmth = table.Column<int>(type: "integer", nullable: false),
                    hue = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_entity_visual_filters", x => x.entity_id);
                    table.CheckConstraint("ck_entity_visual_filter_ranges", "shadows BETWEEN -100 AND 100 AND brightness BETWEEN -100 AND 100 AND contrast BETWEEN -100 AND 100 AND saturation BETWEEN -100 AND 100 AND warmth BETWEEN -100 AND 100 AND hue BETWEEN -180 AND 180");
                    table.ForeignKey(
                        name: "FK_entity_visual_filters_entities_entity_id",
                        column: x => x.entity_id,
                        principalTable: "entities",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "entity_visual_filters");
        }
    }
}
