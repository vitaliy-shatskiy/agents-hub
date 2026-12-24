using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AgentsHub.Memory.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class FactTrigger : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "TriggerMatch",
                table: "mem_Fact",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TriggerTool",
                table: "mem_Fact",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_mem_Fact_TriggerTool",
                table: "mem_Fact",
                column: "TriggerTool",
                filter: "TriggerTool IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_mem_Fact_TriggerTool",
                table: "mem_Fact");

            migrationBuilder.DropColumn(
                name: "TriggerMatch",
                table: "mem_Fact");

            migrationBuilder.DropColumn(
                name: "TriggerTool",
                table: "mem_Fact");
        }
    }
}
