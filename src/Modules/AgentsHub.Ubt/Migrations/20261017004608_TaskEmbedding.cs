using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AgentsHub.Ubt.Migrations
{
    /// <inheritdoc />
    public partial class TaskEmbedding : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ubt_TaskEmbedding",
                columns: table => new
                {
                    TaskId = table.Column<long>(type: "INTEGER", nullable: false),
                    Model = table.Column<string>(type: "TEXT", nullable: false),
                    Dimensions = table.Column<int>(type: "INTEGER", nullable: false),
                    Vector = table.Column<byte[]>(type: "BLOB", nullable: false),
                    TextHash = table.Column<string>(type: "TEXT", nullable: false),
                    EmbeddedAt = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ubt_TaskEmbedding", x => new { x.TaskId, x.Model });
                    table.ForeignKey(
                        name: "FK_ubt_TaskEmbedding_ubt_Task_TaskId",
                        column: x => x.TaskId,
                        principalTable: "ubt_Task",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ubt_TaskEmbedding_Model_EmbeddedAt",
                table: "ubt_TaskEmbedding",
                columns: new[] { "Model", "EmbeddedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ubt_TaskEmbedding");
        }
    }
}
