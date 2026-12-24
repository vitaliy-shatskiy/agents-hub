using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AgentsHub.Memory.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PushEpochAndAudience : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_mem_PushedFact_SessionKey_FactId",
                table: "mem_PushedFact");

            migrationBuilder.DropIndex(
                name: "IX_mem_HintedFact_SessionKey_FactId",
                table: "mem_HintedFact");

            migrationBuilder.AddColumn<int>(
                name: "Epoch",
                table: "mem_PushTurn",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "Epoch",
                table: "mem_PushedFact",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "Epoch",
                table: "mem_HintedFact",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<bool>(
                name: "TriggerSubagents",
                table: "mem_Fact",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateIndex(
                name: "IX_mem_PushedFact_SessionKey_Epoch_FactId",
                table: "mem_PushedFact",
                columns: new[] { "SessionKey", "Epoch", "FactId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_mem_HintedFact_SessionKey_Epoch_FactId",
                table: "mem_HintedFact",
                columns: new[] { "SessionKey", "Epoch", "FactId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_mem_PushedFact_SessionKey_Epoch_FactId",
                table: "mem_PushedFact");

            migrationBuilder.DropIndex(
                name: "IX_mem_HintedFact_SessionKey_Epoch_FactId",
                table: "mem_HintedFact");

            migrationBuilder.DropColumn(
                name: "Epoch",
                table: "mem_PushTurn");

            migrationBuilder.DropColumn(
                name: "Epoch",
                table: "mem_PushedFact");

            migrationBuilder.DropColumn(
                name: "Epoch",
                table: "mem_HintedFact");

            migrationBuilder.DropColumn(
                name: "TriggerSubagents",
                table: "mem_Fact");

            migrationBuilder.CreateIndex(
                name: "IX_mem_PushedFact_SessionKey_FactId",
                table: "mem_PushedFact",
                columns: new[] { "SessionKey", "FactId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_mem_HintedFact_SessionKey_FactId",
                table: "mem_HintedFact",
                columns: new[] { "SessionKey", "FactId" },
                unique: true);
        }
    }
}
