using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AgentFlowCode.Migrations.Sqlite.Migrations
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
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "BacklogItemIds",
                table: "tasks",
                type: "TEXT",
                nullable: false,
                defaultValue: "[]");

            migrationBuilder.AddColumn<bool>(
                name: "WritesBack",
                table: "project_backlogs",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "AssignedTo",
                table: "backlog_items",
                type: "TEXT",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DependsOn",
                table: "backlog_items",
                type: "TEXT",
                nullable: false,
                defaultValue: "[]");

            migrationBuilder.AddColumn<int>(
                name: "Rank",
                table: "backlog_items",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Wave",
                table: "backlog_items",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "WorkedBy",
                table: "backlog_items",
                type: "TEXT",
                maxLength: 16,
                nullable: false,
                defaultValue: "Agents");

            migrationBuilder.AddColumn<Guid>(
                name: "WorkflowId",
                table: "backlog_items",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "backlog_changes",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    BacklogId = table.Column<Guid>(type: "TEXT", nullable: false),
                    ItemId = table.Column<Guid>(type: "TEXT", nullable: false),
                    ItemTitle = table.Column<string>(type: "TEXT", maxLength: 300, nullable: false),
                    RunId = table.Column<Guid>(type: "TEXT", nullable: true),
                    By = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    What = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    Before = table.Column<string>(type: "TEXT", nullable: true),
                    After = table.Column<string>(type: "TEXT", nullable: true),
                    Problem = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true),
                    At = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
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
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    RunId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Source = table.Column<string>(type: "TEXT", nullable: false),
                    EntriesJson = table.Column<string>(type: "TEXT", nullable: false),
                    Notes = table.Column<string>(type: "TEXT", nullable: false),
                    ChangedBy = table.Column<string>(type: "TEXT", nullable: true),
                    AppliedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: true)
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
