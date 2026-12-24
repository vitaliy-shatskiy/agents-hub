using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AgentsHub.Atlas.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class GenerationViews : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Views",
                table: "atlas_Generation",
                type: "TEXT",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Views",
                table: "atlas_Generation");
        }
    }
}
