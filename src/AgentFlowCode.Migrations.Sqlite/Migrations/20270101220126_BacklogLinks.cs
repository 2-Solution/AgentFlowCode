using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AgentFlowCode.Migrations.Sqlite.Migrations
{
    /// <inheritdoc />
    public partial class BacklogLinks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "LinkKeys",
                table: "backlog_items",
                type: "TEXT",
                nullable: false,
                defaultValue: "[]");

            migrationBuilder.AddColumn<Guid>(
                name: "ParentId",
                table: "backlog_items",
                type: "TEXT",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "LinkKeys",
                table: "backlog_items");

            migrationBuilder.DropColumn(
                name: "ParentId",
                table: "backlog_items");
        }
    }
}
