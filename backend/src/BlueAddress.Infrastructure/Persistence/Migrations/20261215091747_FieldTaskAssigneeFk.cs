using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BlueAddress.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class FieldTaskAssigneeFk : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_field_tasks_users_assignee_id",
                table: "field_tasks");

            migrationBuilder.DropIndex(
                name: "ix_field_tasks_assignee_id",
                table: "field_tasks");

            migrationBuilder.DropColumn(
                name: "assignee_id",
                table: "field_tasks");

            migrationBuilder.AddForeignKey(
                name: "fk_field_tasks_users_assignee_user_id",
                table: "field_tasks",
                column: "assignee_user_id",
                principalTable: "users",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_field_tasks_users_assignee_user_id",
                table: "field_tasks");

            migrationBuilder.AddColumn<Guid>(
                name: "assignee_id",
                table: "field_tasks",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_field_tasks_assignee_id",
                table: "field_tasks",
                column: "assignee_id");

            migrationBuilder.AddForeignKey(
                name: "fk_field_tasks_users_assignee_id",
                table: "field_tasks",
                column: "assignee_id",
                principalTable: "users",
                principalColumn: "id");
        }
    }
}
