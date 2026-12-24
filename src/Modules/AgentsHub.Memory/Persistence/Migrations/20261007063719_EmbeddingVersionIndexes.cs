using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AgentsHub.Memory.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class EmbeddingVersionIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_mem_FactEmbedding_Model_EmbeddedAt",
                table: "mem_FactEmbedding",
                columns: new[] { "Model", "EmbeddedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_mem_Fact_ValidTo",
                table: "mem_Fact",
                column: "ValidTo");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_mem_FactEmbedding_Model_EmbeddedAt",
                table: "mem_FactEmbedding");

            migrationBuilder.DropIndex(
                name: "IX_mem_Fact_ValidTo",
                table: "mem_Fact");
        }
    }
}
