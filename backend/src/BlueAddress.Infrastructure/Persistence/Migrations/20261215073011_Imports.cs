using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BlueAddress.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Imports : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "columns_json",
                table: "import_batches",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "imported_at",
                table: "import_batches",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "imported_by_name",
                table: "import_batches",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "mapping_json",
                table: "import_batches",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "options_json",
                table: "import_batches",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "rows_key",
                table: "import_batches",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "sheet_name",
                table: "import_batches",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "skipped_rows",
                table: "import_batches",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "undo_reason",
                table: "import_batches",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "undone_by",
                table: "import_batches",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "warning_rows",
                table: "import_batches",
                type: "integer",
                nullable: false,
                defaultValue: 0);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "columns_json",
                table: "import_batches");

            migrationBuilder.DropColumn(
                name: "imported_at",
                table: "import_batches");

            migrationBuilder.DropColumn(
                name: "imported_by_name",
                table: "import_batches");

            migrationBuilder.DropColumn(
                name: "mapping_json",
                table: "import_batches");

            migrationBuilder.DropColumn(
                name: "options_json",
                table: "import_batches");

            migrationBuilder.DropColumn(
                name: "rows_key",
                table: "import_batches");

            migrationBuilder.DropColumn(
                name: "sheet_name",
                table: "import_batches");

            migrationBuilder.DropColumn(
                name: "skipped_rows",
                table: "import_batches");

            migrationBuilder.DropColumn(
                name: "undo_reason",
                table: "import_batches");

            migrationBuilder.DropColumn(
                name: "undone_by",
                table: "import_batches");

            migrationBuilder.DropColumn(
                name: "warning_rows",
                table: "import_batches");
        }
    }
}
