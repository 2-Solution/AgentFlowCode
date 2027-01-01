using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AgentFlowCode.Migrations.Sqlite.Migrations
{
    /// <inheritdoc />
    public partial class AddProjectWorkflowAssignment : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "ProjectId",
                table: "workflows",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "DefaultWorkflowId",
                table: "projects",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_workflows_ProjectId",
                table: "workflows",
                column: "ProjectId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_workflows_ProjectId",
                table: "workflows");

            migrationBuilder.DropColumn(
                name: "ProjectId",
                table: "workflows");

            migrationBuilder.DropColumn(
                name: "DefaultWorkflowId",
                table: "projects");
        }
    }
}
