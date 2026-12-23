using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AgentsHub.Graph.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SlotOrganisations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "SlotOrgId",
                table: "graph_NodeAttr",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "SlotOrgId",
                table: "graph_Edge",
                type: "INTEGER",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "SlotOrgId",
                table: "graph_NodeAttr");

            migrationBuilder.DropColumn(
                name: "SlotOrgId",
                table: "graph_Edge");
        }
    }
}
