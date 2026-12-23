using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AgentsHub.Memory.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class NestedIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "IndexName",
                table: "mem_IndexLine",
                type: "TEXT",
                nullable: false,
                defaultValue: "",
                collation: "NOCASE");

            migrationBuilder.CreateTable(
                name: "mem_NestedIndex",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    DirectoryId = table.Column<long>(type: "INTEGER", nullable: false),
                    OrgId = table.Column<long>(type: "INTEGER", nullable: false),
                    Name = table.Column<string>(type: "TEXT", nullable: false, collation: "NOCASE"),
                    RealPath = table.Column<string>(type: "TEXT", nullable: false, collation: "NOCASE"),
                    LineEnding = table.Column<string>(type: "TEXT", nullable: false),
                    HasBom = table.Column<bool>(type: "INTEGER", nullable: false),
                    EndsWithNewline = table.Column<bool>(type: "INTEGER", nullable: false),
                    IsRemoved = table.Column<bool>(type: "INTEGER", nullable: false),
                    Revision = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_mem_NestedIndex", x => x.Id);
                    table.CheckConstraint("CK_mem_NestedIndex_LineEnding", "LineEnding IN ('Lf', 'CrLf', 'Mixed')");
                });

            migrationBuilder.CreateIndex(
                name: "IX_mem_NestedIndex_DirectoryId_Name",
                table: "mem_NestedIndex",
                columns: new[] { "DirectoryId", "Name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_mem_NestedIndex_RealPath",
                table: "mem_NestedIndex",
                column: "RealPath");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "mem_NestedIndex");

            migrationBuilder.DropColumn(
                name: "IndexName",
                table: "mem_IndexLine");
        }
    }
}
