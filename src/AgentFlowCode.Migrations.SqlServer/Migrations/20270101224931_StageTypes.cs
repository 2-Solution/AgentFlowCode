using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AgentFlowCode.Migrations.SqlServer.Migrations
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
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "stage_types",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Order = table.Column<int>(type: "int", nullable: false),
                    IsProduction = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_stage_types", x => x.Id);
                });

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
