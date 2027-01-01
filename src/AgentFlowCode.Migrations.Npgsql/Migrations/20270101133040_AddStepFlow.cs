using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AgentFlowCode.Migrations.Npgsql.Migrations
{
    /// <inheritdoc />
    public partial class AddStepFlow : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsFailed",
                table: "run_steps",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<List<string>>(
                name: "Labels",
                table: "backlog_items",
                type: "text[]",
                nullable: false,
                defaultValueSql: "'{}'"); // There are items already.
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "IsFailed",
                table: "run_steps");

            migrationBuilder.DropColumn(
                name: "Labels",
                table: "backlog_items");
        }
    }
}
