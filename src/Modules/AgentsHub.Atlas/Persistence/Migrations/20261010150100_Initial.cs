using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AgentsHub.Atlas.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Initial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "atlas_Generation",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    StartedAt = table.Column<long>(type: "INTEGER", nullable: false),
                    At = table.Column<long>(type: "INTEGER", nullable: false),
                    By = table.Column<string>(type: "TEXT", nullable: false),
                    Slots = table.Column<int>(type: "INTEGER", nullable: false),
                    Added = table.Column<int>(type: "INTEGER", nullable: false),
                    Removed = table.Column<int>(type: "INTEGER", nullable: false),
                    Dropped = table.Column<int>(type: "INTEGER", nullable: false),
                    AttrsChanged = table.Column<int>(type: "INTEGER", nullable: false),
                    Problems = table.Column<int>(type: "INTEGER", nullable: false),
                    Notes = table.Column<int>(type: "INTEGER", nullable: false),
                    Revision = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_atlas_Generation", x => x.Id);
                    table.CheckConstraint("CK_atlas_Generation_By", "By IN ('push', 'refresh')");
                });

            migrationBuilder.CreateTable(
                name: "atlas_GenerationOrg",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    GenerationId = table.Column<long>(type: "INTEGER", nullable: false),
                    OrgId = table.Column<long>(type: "INTEGER", nullable: false),
                    Slots = table.Column<int>(type: "INTEGER", nullable: false),
                    Added = table.Column<int>(type: "INTEGER", nullable: false),
                    Removed = table.Column<int>(type: "INTEGER", nullable: false),
                    Dropped = table.Column<int>(type: "INTEGER", nullable: false),
                    AttrsChanged = table.Column<int>(type: "INTEGER", nullable: false),
                    Counted = table.Column<bool>(type: "INTEGER", nullable: false),
                    Revision = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_atlas_GenerationOrg", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_atlas_Generation_At",
                table: "atlas_Generation",
                column: "At");

            migrationBuilder.CreateIndex(
                name: "IX_atlas_GenerationOrg_GenerationId_OrgId",
                table: "atlas_GenerationOrg",
                columns: new[] { "GenerationId", "OrgId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_atlas_GenerationOrg_OrgId",
                table: "atlas_GenerationOrg",
                column: "OrgId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "atlas_Generation");

            migrationBuilder.DropTable(
                name: "atlas_GenerationOrg");
        }
    }
}
