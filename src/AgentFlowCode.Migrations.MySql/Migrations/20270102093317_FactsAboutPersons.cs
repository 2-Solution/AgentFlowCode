using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AgentFlowCode.Migrations.MySql.Migrations
{
    /// <inheritdoc />
    public partial class FactsAboutPersons : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Those about projects are no longer kept (ADR 0069, issue #121).
            migrationBuilder.Sql("DELETE FROM `known_facts` WHERE `UserId` IS NULL");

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
                type: "char(36)",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                collation: "ascii_general_ci",
                oldClrType: typeof(Guid),
                oldType: "char(36)",
                oldNullable: true)
                .OldAnnotation("Relational:Collation", "ascii_general_ci");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<Guid>(
                name: "UserId",
                table: "known_facts",
                type: "char(36)",
                nullable: true,
                collation: "ascii_general_ci",
                oldClrType: typeof(Guid),
                oldType: "char(36)")
                .OldAnnotation("Relational:Collation", "ascii_general_ci");

            migrationBuilder.AddColumn<Guid>(
                name: "ProjectId",
                table: "known_facts",
                type: "char(36)",
                nullable: true,
                collation: "ascii_general_ci");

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
