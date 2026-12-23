using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AgentsHub.Storage.Migrations
{
    /// <inheritdoc />
    public partial class LogWriteId : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "WriteId",
                table: "log_Change",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_log_Change_WriteId",
                table: "log_Change",
                column: "WriteId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_log_Change_WriteId",
                table: "log_Change");

            migrationBuilder.DropColumn(
                name: "WriteId",
                table: "log_Change");
        }
    }
}
