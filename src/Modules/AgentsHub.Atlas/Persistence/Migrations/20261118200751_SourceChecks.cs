using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AgentsHub.Atlas.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SourceChecks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "atlas_SourceCheck",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    At = table.Column<long>(type: "INTEGER", nullable: false),
                    View = table.Column<string>(type: "TEXT", nullable: false),
                    Outcome = table.Column<string>(type: "TEXT", nullable: false),
                    SourcesChanged = table.Column<int>(type: "INTEGER", nullable: false),
                    Reason = table.Column<string>(type: "TEXT", nullable: true),
                    Revision = table.Column<long>(type: "INTEGER", nullable: false),
                    OrgId = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_atlas_SourceCheck", x => x.Id);
                    table.CheckConstraint("CK_atlas_SourceCheck_Outcome", "Outcome IN ('changed', 'unchanged', 'not-run')");
                });

            migrationBuilder.CreateIndex(
                name: "IX_atlas_SourceCheck_OrgId_Id",
                table: "atlas_SourceCheck",
                columns: new[] { "OrgId", "Id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "atlas_SourceCheck");
        }
    }
}
