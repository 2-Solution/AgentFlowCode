using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AgentFlowCode.Migrations.Npgsql.Migrations
{
    /// <inheritdoc />
    public partial class AddAgentAccess : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "agent_access",
                columns: table => new
                {
                    Harness = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    By = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    InferenceSystemId = table.Column<Guid>(type: "uuid", nullable: true),
                    Model = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_agent_access", x => x.Harness);
                    table.ForeignKey(
                        name: "FK_agent_access_inference_systems_InferenceSystemId",
                        column: x => x.InferenceSystemId,
                        principalTable: "inference_systems",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "IX_agent_access_InferenceSystemId",
                table: "agent_access",
                column: "InferenceSystemId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "agent_access");
        }
    }
}
