using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BlueAddress.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Houses : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "number_needs_reconfirm",
                table: "houses",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "submitted_at",
                table: "houses",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "submitted_by",
                table: "houses",
                type: "uuid",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "number_needs_reconfirm",
                table: "houses");

            migrationBuilder.DropColumn(
                name: "submitted_at",
                table: "houses");

            migrationBuilder.DropColumn(
                name: "submitted_by",
                table: "houses");
        }
    }
}
