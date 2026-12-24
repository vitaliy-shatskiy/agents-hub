using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AgentsHub.Graph.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class NodeKindIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_graph_Node_Kind",
                table: "graph_Node",
                column: "Kind");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_graph_Node_Kind",
                table: "graph_Node");
        }
    }
}
