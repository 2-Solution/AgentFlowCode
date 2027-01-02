using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AgentFlowCode.Migrations.SqlServer.Migrations
{
    /// <inheritdoc />
    public partial class FactsAboutPersons : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Those about projects are no longer kept (ADR 0069, issue #121).
            migrationBuilder.Sql("DELETE FROM [known_facts] WHERE [UserId] IS NULL");

            migrationBuilder.DropForeignKey(
                name: "FK_known_facts_projects_ProjectId",
                table: "known_facts");

            migrationBuilder.DropIndex(
                name: "IX_known_facts_ProjectId",
                table: "known_facts");

            migrationBuilder.DropColumn(
                name: "ProjectId",
                table: "known_facts");

            migrationBuilder.AlterColumn<Guid>(
                name: "UserId",
                table: "known_facts",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uniqueidentifier",
                oldNullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<Guid>(
                name: "UserId",
                table: "known_facts",
                type: "uniqueidentifier",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uniqueidentifier");

            migrationBuilder.AddColumn<Guid>(
                name: "ProjectId",
                table: "known_facts",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_known_facts_ProjectId",
                table: "known_facts",
                column: "ProjectId");

            migrationBuilder.AddForeignKey(
                name: "FK_known_facts_projects_ProjectId",
                table: "known_facts",
                column: "ProjectId",
                principalTable: "projects",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }
    }
}
