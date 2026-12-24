using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AgentsHub.Site.Migrations
{
    /// <inheritdoc />
    public partial class SigninLinkProvenance : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Agent",
                table: "site_SigninLink",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AgentSession",
                table: "site_SigninLink",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "MadeBy",
                table: "site_SigninLink",
                type: "TEXT",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Agent",
                table: "site_SigninLink");

            migrationBuilder.DropColumn(
                name: "AgentSession",
                table: "site_SigninLink");

            migrationBuilder.DropColumn(
                name: "MadeBy",
                table: "site_SigninLink");
        }
    }
}
