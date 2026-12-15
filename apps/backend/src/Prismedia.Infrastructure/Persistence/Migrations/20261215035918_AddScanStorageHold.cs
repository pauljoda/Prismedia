using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Prismedia.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddScanStorageHold : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "removal_approved",
                table: "scanned_files",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "storage_hold",
                table: "scanned_files",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateIndex(
                name: "IX_scanned_files_library_root_id",
                table: "scanned_files",
                column: "library_root_id",
                filter: "storage_hold = true");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_scanned_files_library_root_id",
                table: "scanned_files");

            migrationBuilder.DropColumn(
                name: "removal_approved",
                table: "scanned_files");

            migrationBuilder.DropColumn(
                name: "storage_hold",
                table: "scanned_files");
        }
    }
}
