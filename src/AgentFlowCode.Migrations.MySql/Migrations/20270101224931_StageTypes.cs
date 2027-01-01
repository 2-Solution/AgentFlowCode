using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AgentFlowCode.Migrations.MySql.Migrations
{
    /// <inheritdoc />
    public partial class StageTypes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "TypeId",
                table: "project_stages",
                type: "char(36)",
                nullable: true,
                collation: "ascii_general_ci");

            migrationBuilder.CreateTable(
                name: "stage_types",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_general_ci"),
                    Name = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: false, collation: "utf8mb4_bin")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    Order = table.Column<int>(type: "int", nullable: false),
                    IsProduction = table.Column<bool>(type: "tinyint(1)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_stage_types", x => x.Id);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "IX_project_stages_TypeId",
                table: "project_stages",
                column: "TypeId");

            migrationBuilder.CreateIndex(
                name: "IX_stage_types_Name",
                table: "stage_types",
                column: "Name",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_project_stages_stage_types_TypeId",
                table: "project_stages",
                column: "TypeId",
                principalTable: "stage_types",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_project_stages_stage_types_TypeId",
                table: "project_stages");

            migrationBuilder.DropTable(
                name: "stage_types");

            migrationBuilder.DropIndex(
                name: "IX_project_stages_TypeId",
                table: "project_stages");

            migrationBuilder.DropColumn(
                name: "TypeId",
                table: "project_stages");
        }
    }
}
