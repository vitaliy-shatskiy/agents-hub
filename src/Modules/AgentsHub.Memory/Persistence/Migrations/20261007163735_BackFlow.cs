using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AgentsHub.Memory.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class BackFlow : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IndexEndsWithNewline",
                table: "mem_Directory",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "IndexHasBom",
                table: "mem_Directory",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "IndexLineEnding",
                table: "mem_Directory",
                type: "TEXT",
                nullable: false,
                defaultValue: "Lf");

            migrationBuilder.CreateTable(
                name: "mem_Conflict",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    OrgId = table.Column<long>(type: "INTEGER", nullable: false),
                    CardId = table.Column<long>(type: "INTEGER", nullable: false),
                    HubFactId = table.Column<long>(type: "INTEGER", nullable: true),
                    FileFactId = table.Column<long>(type: "INTEGER", nullable: true),
                    HubText = table.Column<string>(type: "TEXT", nullable: false),
                    FileText = table.Column<string>(type: "TEXT", nullable: false),
                    Notice = table.Column<string>(type: "TEXT", nullable: false),
                    DetectedAt = table.Column<long>(type: "INTEGER", nullable: false),
                    ResolvedAt = table.Column<long>(type: "INTEGER", nullable: true),
                    Revision = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_mem_Conflict", x => x.Id);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_mem_Directory_IndexLineEnding",
                table: "mem_Directory",
                sql: "IndexLineEnding IN ('Lf', 'CrLf', 'Mixed')");

            migrationBuilder.CreateIndex(
                name: "IX_mem_Conflict_CardId_ResolvedAt",
                table: "mem_Conflict",
                columns: new[] { "CardId", "ResolvedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "mem_Conflict");

            migrationBuilder.DropCheckConstraint(
                name: "CK_mem_Directory_IndexLineEnding",
                table: "mem_Directory");

            migrationBuilder.DropColumn(
                name: "IndexEndsWithNewline",
                table: "mem_Directory");

            migrationBuilder.DropColumn(
                name: "IndexHasBom",
                table: "mem_Directory");

            migrationBuilder.DropColumn(
                name: "IndexLineEnding",
                table: "mem_Directory");
        }
    }
}
