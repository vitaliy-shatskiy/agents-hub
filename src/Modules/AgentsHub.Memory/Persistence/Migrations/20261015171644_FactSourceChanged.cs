using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AgentsHub.Memory.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class FactSourceChanged : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "SourceChanged",
                table: "mem_Fact",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "SourceChangedAt",
                table: "mem_Fact",
                type: "INTEGER",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "SourceChanged",
                table: "mem_Fact");

            migrationBuilder.DropColumn(
                name: "SourceChangedAt",
                table: "mem_Fact");
        }
    }
}
