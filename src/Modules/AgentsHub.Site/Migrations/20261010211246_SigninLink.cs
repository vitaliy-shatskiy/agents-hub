using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AgentsHub.Site.Migrations
{
    /// <inheritdoc />
    public partial class SigninLink : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "site_SigninLink",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Access = table.Column<string>(type: "TEXT", nullable: false),
                    Minutes = table.Column<int>(type: "INTEGER", nullable: false),
                    ExpiresAt = table.Column<long>(type: "INTEGER", nullable: false),
                    UsedAt = table.Column<long>(type: "INTEGER", nullable: true),
                    SessionUntil = table.Column<long>(type: "INTEGER", nullable: true),
                    Session = table.Column<string>(type: "TEXT", nullable: true),
                    EndedAt = table.Column<long>(type: "INTEGER", nullable: true),
                    Revision = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_site_SigninLink", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "site_SigninLinkSecret",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false),
                    TokenHash = table.Column<byte[]>(type: "BLOB", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_site_SigninLinkSecret", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_site_SigninLinkSecret_TokenHash",
                table: "site_SigninLinkSecret",
                column: "TokenHash",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "site_SigninLink");

            migrationBuilder.DropTable(
                name: "site_SigninLinkSecret");
        }
    }
}
