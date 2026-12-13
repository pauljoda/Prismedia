using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Prismedia.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddImageDetails : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "image_details",
                columns: table => new
                {
                    entity_id = table.Column<Guid>(type: "uuid", nullable: false),
                    taken_at_local = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    utc_offset_minutes = table.Column<int>(type: "integer", nullable: true),
                    date_source = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    camera_make = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    camera_model = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    lens_model = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    aperture = table.Column<double>(type: "double precision", nullable: true),
                    exposure_seconds = table.Column<double>(type: "double precision", nullable: true),
                    iso = table.Column<int>(type: "integer", nullable: true),
                    focal_length_mm = table.Column<double>(type: "double precision", nullable: true),
                    focal_length_35mm = table.Column<double>(type: "double precision", nullable: true),
                    latitude = table.Column<double>(type: "double precision", nullable: true),
                    longitude = table.Column<double>(type: "double precision", nullable: true),
                    altitude_meters = table.Column<double>(type: "double precision", nullable: true),
                    reader_version = table.Column<int>(type: "integer", nullable: false),
                    read_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_image_details", x => x.entity_id);
                    table.ForeignKey(
                        name: "FK_image_details_entities_entity_id",
                        column: x => x.entity_id,
                        principalTable: "entities",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_image_details_taken_at_local",
                table: "image_details",
                column: "taken_at_local");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "image_details");
        }
    }
}
