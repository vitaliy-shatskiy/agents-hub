using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AgentsHub.Sessions.Migrations
{
    /// <inheritdoc />
    public partial class Initial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "sess_CapsuleMark",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ProjectId = table.Column<long>(type: "INTEGER", nullable: false),
                    LastSeenSeq = table.Column<long>(type: "INTEGER", nullable: false),
                    Revision = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_sess_CapsuleMark", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "sess_PlaceholderMap",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Placeholder = table.Column<string>(type: "TEXT", nullable: false),
                    TaskId = table.Column<long>(type: "INTEGER", nullable: false),
                    SessionKey = table.Column<string>(type: "TEXT", nullable: true),
                    AckedAt = table.Column<long>(type: "INTEGER", nullable: true),
                    CreatedAt = table.Column<long>(type: "INTEGER", nullable: false),
                    Revision = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_sess_PlaceholderMap", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "sess_Session",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    SessionKey = table.Column<string>(type: "TEXT", nullable: false),
                    Account = table.Column<string>(type: "TEXT", nullable: true),
                    Model = table.Column<string>(type: "TEXT", nullable: true),
                    Agent = table.Column<string>(type: "TEXT", nullable: true),
                    ProjectId = table.Column<long>(type: "INTEGER", nullable: true),
                    Cwd = table.Column<string>(type: "TEXT", nullable: false),
                    StartedAt = table.Column<long>(type: "INTEGER", nullable: false),
                    LastSeenAt = table.Column<long>(type: "INTEGER", nullable: false),
                    EndedAt = table.Column<long>(type: "INTEGER", nullable: true),
                    Revision = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_sess_Session", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_sess_CapsuleMark_ProjectId",
                table: "sess_CapsuleMark",
                column: "ProjectId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_sess_PlaceholderMap_Placeholder",
                table: "sess_PlaceholderMap",
                column: "Placeholder",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_sess_PlaceholderMap_SessionKey_AckedAt",
                table: "sess_PlaceholderMap",
                columns: new[] { "SessionKey", "AckedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_sess_Session_SessionKey",
                table: "sess_Session",
                column: "SessionKey",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "sess_CapsuleMark");

            migrationBuilder.DropTable(
                name: "sess_PlaceholderMap");

            migrationBuilder.DropTable(
                name: "sess_Session");
        }
    }
}
