using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AgentsHub.Storage.Migrations
{
    /// <inheritdoc />
    public partial class ChangeEntitySeqIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_log_Change_Entity_Seq",
                table: "log_Change",
                columns: new[] { "Entity", "Seq" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_log_Change_Entity_Seq",
                table: "log_Change");
        }
    }
}
