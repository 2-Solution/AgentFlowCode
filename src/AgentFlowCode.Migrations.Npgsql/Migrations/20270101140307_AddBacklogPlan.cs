using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AgentFlowCode.Migrations.Npgsql.Migrations
{
    /// <inheritdoc />
    public partial class AddBacklogPlan : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "BacklogId",
                table: "tasks",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<List<Guid>>(
                name: "BacklogItemIds",
                table: "tasks",
                type: "uuid[]",
                nullable: false,
                defaultValueSql: "'{}'");

            migrationBuilder.AddColumn<bool>(
                name: "WritesBack",
                table: "project_backlogs",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "AssignedTo",
                table: "backlog_items",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<List<Guid>>(
                name: "DependsOn",
                table: "backlog_items",
                type: "uuid[]",
                nullable: false,
                defaultValueSql: "'{}'");

            migrationBuilder.AddColumn<int>(
                name: "Rank",
                table: "backlog_items",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Wave",
                table: "backlog_items",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "WorkedBy",
                table: "backlog_items",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "Agents");

            migrationBuilder.AddColumn<Guid>(
                name: "WorkflowId",
                table: "backlog_items",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "backlog_changes",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    BacklogId = table.Column<Guid>(type: "uuid", nullable: false),
                    ItemId = table.Column<Guid>(type: "uuid", nullable: false),
                    ItemTitle = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    RunId = table.Column<Guid>(type: "uuid", nullable: true),
                    By = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    What = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    Before = table.Column<string>(type: "text", nullable: true),
                    After = table.Column<string>(type: "text", nullable: true),
                    Problem = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    At = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_backlog_changes", x => x.Id);
                    table.ForeignKey(
                        name: "FK_backlog_changes_project_backlogs_BacklogId",
                        column: x => x.BacklogId,
                        principalTable: "project_backlogs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "backlog_proposals",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    RunId = table.Column<Guid>(type: "uuid", nullable: false),
                    Source = table.Column<string>(type: "text", nullable: false),
                    EntriesJson = table.Column<string>(type: "text", nullable: false),
                    Notes = table.Column<List<string>>(type: "text[]", nullable: false),
                    ChangedBy = table.Column<string>(type: "text", nullable: true),
                    AppliedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_backlog_proposals", x => x.Id);
                    table.ForeignKey(
                        name: "FK_backlog_proposals_workflow_runs_RunId",
                        column: x => x.RunId,
                        principalTable: "workflow_runs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_tasks_BacklogId",
                table: "tasks",
                column: "BacklogId");

            migrationBuilder.CreateIndex(
                name: "IX_backlog_changes_BacklogId_At",
                table: "backlog_changes",
                columns: new[] { "BacklogId", "At" });

            migrationBuilder.CreateIndex(
                name: "IX_backlog_proposals_RunId",
                table: "backlog_proposals",
                column: "RunId",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_tasks_project_backlogs_BacklogId",
                table: "tasks",
                column: "BacklogId",
                principalTable: "project_backlogs",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_tasks_project_backlogs_BacklogId",
                table: "tasks");

            migrationBuilder.DropTable(
                name: "backlog_changes");

            migrationBuilder.DropTable(
                name: "backlog_proposals");

            migrationBuilder.DropIndex(
                name: "IX_tasks_BacklogId",
                table: "tasks");

            migrationBuilder.DropColumn(
                name: "BacklogId",
                table: "tasks");

            migrationBuilder.DropColumn(
                name: "BacklogItemIds",
                table: "tasks");

            migrationBuilder.DropColumn(
                name: "WritesBack",
                table: "project_backlogs");

            migrationBuilder.DropColumn(
                name: "AssignedTo",
                table: "backlog_items");

            migrationBuilder.DropColumn(
                name: "DependsOn",
                table: "backlog_items");

            migrationBuilder.DropColumn(
                name: "Rank",
                table: "backlog_items");

            migrationBuilder.DropColumn(
                name: "Wave",
                table: "backlog_items");

            migrationBuilder.DropColumn(
                name: "WorkedBy",
                table: "backlog_items");

            migrationBuilder.DropColumn(
                name: "WorkflowId",
                table: "backlog_items");
        }
    }
}
