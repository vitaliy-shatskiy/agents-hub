using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AgentsHub.Memory.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class StandingAndGoal : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Goal",
                table: "mem_PushTurn",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "GoalOwed",
                table: "mem_PushTurn",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateIndex(
                name: "IX_mem_Fact_Kind",
                table: "mem_Fact",
                column: "Kind",
                filter: "Kind IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_mem_Fact_Kind",
                table: "mem_Fact");

            migrationBuilder.DropColumn(
                name: "GoalOwed",
                table: "mem_PushTurn");

            migrationBuilder.DropColumn(
                name: "Goal",
                table: "mem_PushTurn");
        }
    }
}
