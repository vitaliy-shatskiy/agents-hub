using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AgentsHub.Memory.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class FactExpiry : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "ExpiresAt",
                table: "mem_Fact",
                type: "INTEGER",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ExpiresAt",
                table: "mem_Fact");
        }
    }
}
