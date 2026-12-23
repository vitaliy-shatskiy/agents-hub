using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AgentsHub.Graph.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class NodeAttrsAndEdgeLines : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Attrs",
                table: "graph_Edge",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Line",
                table: "graph_Edge",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "graph_NodeAttr",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    OrgId = table.Column<long>(type: "INTEGER", nullable: false),
                    NodeId = table.Column<long>(type: "INTEGER", nullable: false),
                    Origin = table.Column<string>(type: "TEXT", nullable: false),
                    SourcePath = table.Column<string>(type: "TEXT", nullable: false),
                    Line = table.Column<int>(type: "INTEGER", nullable: true),
                    Json = table.Column<string>(type: "TEXT", nullable: false),
                    IsRemoved = table.Column<bool>(type: "INTEGER", nullable: false),
                    Revision = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_graph_NodeAttr", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_graph_NodeAttr_NodeId_Origin_SourcePath",
                table: "graph_NodeAttr",
                columns: new[] { "NodeId", "Origin", "SourcePath" },
                unique: true,
                filter: "IsRemoved = 0");

            migrationBuilder.CreateIndex(
                name: "IX_graph_NodeAttr_Origin_SourcePath",
                table: "graph_NodeAttr",
                columns: new[] { "Origin", "SourcePath" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "graph_NodeAttr");

            migrationBuilder.DropColumn(
                name: "Attrs",
                table: "graph_Edge");

            migrationBuilder.DropColumn(
                name: "Line",
                table: "graph_Edge");
        }
    }
}
