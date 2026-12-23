using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AgentsHub.Memory.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SiteMemory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "CheckedAt",
                table: "mem_Fact",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "mem_SimilarDismissal",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    FactA = table.Column<long>(type: "INTEGER", nullable: false),
                    FactB = table.Column<long>(type: "INTEGER", nullable: false),
                    OrgId = table.Column<long>(type: "INTEGER", nullable: false),
                    At = table.Column<long>(type: "INTEGER", nullable: false),
                    Revision = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_mem_SimilarDismissal", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_mem_SimilarDismissal_FactA_FactB",
                table: "mem_SimilarDismissal",
                columns: new[] { "FactA", "FactB" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "mem_SimilarDismissal");

            migrationBuilder.DropColumn(
                name: "CheckedAt",
                table: "mem_Fact");
        }
    }
}
