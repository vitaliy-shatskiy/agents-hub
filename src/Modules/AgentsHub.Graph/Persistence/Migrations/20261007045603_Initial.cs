using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AgentsHub.Graph.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Initial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "graph_Edge",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    OrgId = table.Column<long>(type: "INTEGER", nullable: false),
                    FromId = table.Column<long>(type: "INTEGER", nullable: false),
                    ToId = table.Column<long>(type: "INTEGER", nullable: false),
                    Kind = table.Column<string>(type: "TEXT", nullable: false),
                    Origin = table.Column<string>(type: "TEXT", nullable: false),
                    SourcePath = table.Column<string>(type: "TEXT", nullable: true),
                    Confidence = table.Column<double>(type: "REAL", nullable: false),
                    FingerprintSeen = table.Column<string>(type: "TEXT", nullable: true),
                    IsRemoved = table.Column<bool>(type: "INTEGER", nullable: false),
                    Revision = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_graph_Edge", x => x.Id);
                    table.CheckConstraint("CK_graph_Edge_Confidence", "Confidence >= 0 AND Confidence <= 1");
                });

            migrationBuilder.CreateTable(
                name: "graph_Node",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    OrgId = table.Column<long>(type: "INTEGER", nullable: false),
                    Kind = table.Column<string>(type: "TEXT", nullable: false),
                    Key = table.Column<string>(type: "TEXT", nullable: false),
                    Label = table.Column<string>(type: "TEXT", nullable: false),
                    Fingerprint = table.Column<string>(type: "TEXT", nullable: true),
                    FingerprintAt = table.Column<long>(type: "INTEGER", nullable: true),
                    IsUnresolved = table.Column<bool>(type: "INTEGER", nullable: false),
                    IsRemoved = table.Column<bool>(type: "INTEGER", nullable: false),
                    Revision = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_graph_Node", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_graph_Edge_AgentLink",
                table: "graph_Edge",
                columns: new[] { "FromId", "ToId", "Kind" },
                unique: true,
                filter: "Origin = 'agent' AND IsRemoved = 0");

            migrationBuilder.CreateIndex(
                name: "IX_graph_Edge_FromId_ToId_Kind_Origin_SourcePath",
                table: "graph_Edge",
                columns: new[] { "FromId", "ToId", "Kind", "Origin", "SourcePath" },
                unique: true,
                filter: "IsRemoved = 0");

            migrationBuilder.CreateIndex(
                name: "IX_graph_Edge_Origin_SourcePath",
                table: "graph_Edge",
                columns: new[] { "Origin", "SourcePath" });

            migrationBuilder.CreateIndex(
                name: "IX_graph_Edge_ToId",
                table: "graph_Edge",
                column: "ToId");

            migrationBuilder.CreateIndex(
                name: "IX_graph_Node_IsUnresolved",
                table: "graph_Node",
                column: "IsUnresolved");

            migrationBuilder.CreateIndex(
                name: "IX_graph_Node_Kind_Key",
                table: "graph_Node",
                columns: new[] { "Kind", "Key" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "graph_Edge");

            migrationBuilder.DropTable(
                name: "graph_Node");
        }
    }
}
