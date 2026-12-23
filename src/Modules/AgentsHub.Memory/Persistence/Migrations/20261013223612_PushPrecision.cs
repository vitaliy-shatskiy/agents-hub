using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AgentsHub.Memory.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PushPrecision : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Anchor",
                table: "mem_PushedFact",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "ReferencedAt",
                table: "mem_PushedFact",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "mem_FactUsage",
                columns: table => new
                {
                    FactId = table.Column<long>(type: "INTEGER", nullable: false),
                    PushCount = table.Column<int>(type: "INTEGER", nullable: false),
                    HintCount = table.Column<int>(type: "INTEGER", nullable: false),
                    CutCount = table.Column<int>(type: "INTEGER", nullable: false),
                    UseCount = table.Column<int>(type: "INTEGER", nullable: false),
                    LastPushedAt = table.Column<long>(type: "INTEGER", nullable: true),
                    LastUsedAt = table.Column<long>(type: "INTEGER", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_mem_FactUsage", x => x.FactId);
                });

            migrationBuilder.CreateTable(
                name: "mem_HintedFact",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    SessionKey = table.Column<string>(type: "TEXT", nullable: false),
                    FactId = table.Column<long>(type: "INTEGER", nullable: false),
                    Turn = table.Column<int>(type: "INTEGER", nullable: false),
                    HintedAt = table.Column<long>(type: "INTEGER", nullable: false),
                    ReferencedAt = table.Column<long>(type: "INTEGER", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_mem_HintedFact", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_mem_HintedFact_SessionKey_FactId",
                table: "mem_HintedFact",
                columns: new[] { "SessionKey", "FactId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "mem_FactUsage");

            migrationBuilder.DropTable(
                name: "mem_HintedFact");

            migrationBuilder.DropColumn(
                name: "Anchor",
                table: "mem_PushedFact");

            migrationBuilder.DropColumn(
                name: "ReferencedAt",
                table: "mem_PushedFact");
        }
    }
}
