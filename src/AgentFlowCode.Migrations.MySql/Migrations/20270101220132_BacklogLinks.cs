using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AgentFlowCode.Migrations.MySql.Migrations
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
                type: "longtext",
                nullable: false)
                .Annotation("MySql:CharSet", "utf8mb4");

            // A text column takes no default here, and empty text is no list.
            migrationBuilder.Sql("UPDATE backlog_items SET LinkKeys = '[]'");

            migrationBuilder.AddColumn<Guid>(
                name: "ParentId",
                table: "backlog_items",
                type: "char(36)",
                nullable: true,
                collation: "ascii_general_ci");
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
