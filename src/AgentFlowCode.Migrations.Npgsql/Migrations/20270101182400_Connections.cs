using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AgentFlowCode.Migrations.Npgsql.Migrations
{
    /// <inheritdoc />
    public partial class Connections : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "ConnectionId",
                table: "project_stages",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ConnectionId",
                table: "project_repositories",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ConnectionId",
                table: "project_backlogs",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "connections",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Address = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    CredentialEnvVar = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    ProtectedToken = table.Column<string>(type: "text", nullable: true),
                    ForAllProjects = table.Column<bool>(type: "boolean", nullable: false),
                    ProjectIds = table.Column<List<Guid>>(type: "uuid[]", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_connections", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "responsibilities",
                columns: table => new
                {
                    ResourceId = table.Column<Guid>(type: "uuid", nullable: false),
                    Duty = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_responsibilities", x => new { x.ResourceId, x.Duty, x.UserId });
                    table.ForeignKey(
                        name: "FK_responsibilities_users_UserId",
                        column: x => x.UserId,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_project_stages_ConnectionId",
                table: "project_stages",
                column: "ConnectionId");

            migrationBuilder.CreateIndex(
                name: "IX_project_repositories_ConnectionId",
                table: "project_repositories",
                column: "ConnectionId");

            migrationBuilder.CreateIndex(
                name: "IX_project_backlogs_ConnectionId",
                table: "project_backlogs",
                column: "ConnectionId");

            migrationBuilder.CreateIndex(
                name: "IX_responsibilities_UserId",
                table: "responsibilities",
                column: "UserId");

            migrationBuilder.AddForeignKey(
                name: "FK_project_backlogs_connections_ConnectionId",
                table: "project_backlogs",
                column: "ConnectionId",
                principalTable: "connections",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_project_repositories_connections_ConnectionId",
                table: "project_repositories",
                column: "ConnectionId",
                principalTable: "connections",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_project_stages_connections_ConnectionId",
                table: "project_stages",
                column: "ConnectionId",
                principalTable: "connections",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_project_backlogs_connections_ConnectionId",
                table: "project_backlogs");

            migrationBuilder.DropForeignKey(
                name: "FK_project_repositories_connections_ConnectionId",
                table: "project_repositories");

            migrationBuilder.DropForeignKey(
                name: "FK_project_stages_connections_ConnectionId",
                table: "project_stages");

            migrationBuilder.DropTable(
                name: "connections");

            migrationBuilder.DropTable(
                name: "responsibilities");

            migrationBuilder.DropIndex(
                name: "IX_project_stages_ConnectionId",
                table: "project_stages");

            migrationBuilder.DropIndex(
                name: "IX_project_repositories_ConnectionId",
                table: "project_repositories");

            migrationBuilder.DropIndex(
                name: "IX_project_backlogs_ConnectionId",
                table: "project_backlogs");

            migrationBuilder.DropColumn(
                name: "ConnectionId",
                table: "project_stages");

            migrationBuilder.DropColumn(
                name: "ConnectionId",
                table: "project_repositories");

            migrationBuilder.DropColumn(
                name: "ConnectionId",
                table: "project_backlogs");
        }
    }
}
