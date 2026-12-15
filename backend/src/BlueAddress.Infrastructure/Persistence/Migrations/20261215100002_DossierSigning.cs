using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BlueAddress.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class DossierSigning : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "certificate_no",
                table: "admin_dossiers",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "signature_provider",
                table: "admin_dossiers",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "signed_at",
                table: "admin_dossiers",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "signed_by",
                table: "admin_dossiers",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "survey_task_id",
                table: "admin_dossiers",
                type: "uuid",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "certificate_no",
                table: "admin_dossiers");

            migrationBuilder.DropColumn(
                name: "signature_provider",
                table: "admin_dossiers");

            migrationBuilder.DropColumn(
                name: "signed_at",
                table: "admin_dossiers");

            migrationBuilder.DropColumn(
                name: "signed_by",
                table: "admin_dossiers");

            migrationBuilder.DropColumn(
                name: "survey_task_id",
                table: "admin_dossiers");
        }
    }
}
