using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AgentFlowCode.Migrations.Npgsql.Migrations
{
    /// <inheritdoc />
    public partial class AddTaskAutomation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_tasks_BacklogItemId",
                table: "tasks");

            migrationBuilder.DropIndex(
                name: "IX_backlog_items_BacklogId",
                table: "backlog_items");

            migrationBuilder.AddColumn<string>(
                name: "State",
                table: "tasks",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "Created");

            migrationBuilder.AddColumn<bool>(
                name: "AutoCreateTasks",
                table: "projects",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<string>(
                name: "RequiredItemState",
                table: "projects",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "Open");

            migrationBuilder.AddColumn<string>(
                name: "StartMode",
                table: "projects",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "Manual");

            migrationBuilder.AddColumn<string>(
                name: "State",
                table: "backlog_items",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "Open");

            migrationBuilder.CreateIndex(
                name: "IX_tasks_BacklogItemId",
                table: "tasks",
                column: "BacklogItemId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_backlog_items_BacklogId_ExternalId",
                table: "backlog_items",
                columns: new[] { "BacklogId", "ExternalId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_tasks_BacklogItemId",
                table: "tasks");

            migrationBuilder.DropIndex(
                name: "IX_backlog_items_BacklogId_ExternalId",
                table: "backlog_items");

            migrationBuilder.DropColumn(
                name: "State",
                table: "tasks");

            migrationBuilder.DropColumn(
                name: "AutoCreateTasks",
                table: "projects");

            migrationBuilder.DropColumn(
                name: "RequiredItemState",
                table: "projects");

            migrationBuilder.DropColumn(
                name: "StartMode",
                table: "projects");

            migrationBuilder.DropColumn(
                name: "State",
                table: "backlog_items");

            migrationBuilder.CreateIndex(
                name: "IX_tasks_BacklogItemId",
                table: "tasks",
                column: "BacklogItemId");

            migrationBuilder.CreateIndex(
                name: "IX_backlog_items_BacklogId",
                table: "backlog_items",
                column: "BacklogId");
        }
    }
}
