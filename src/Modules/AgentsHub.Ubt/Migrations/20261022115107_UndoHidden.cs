using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AgentsHub.Ubt.Migrations
{
    /// <inheritdoc />
    public partial class UndoHidden : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "HiddenByUndo",
                table: "ubt_TaskNote",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "HiddenByUndo",
                table: "ubt_Link",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "ubt_Undo",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Horizon = table.Column<long>(type: "INTEGER", nullable: false),
                    UndoWriteId = table.Column<long>(type: "INTEGER", nullable: true),
                    TargetWriteId = table.Column<long>(type: "INTEGER", nullable: false),
                    Kind = table.Column<string>(type: "TEXT", nullable: false),
                    Fields = table.Column<string>(type: "TEXT", nullable: false),
                    At = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ubt_Undo", x => x.Id);
                    table.CheckConstraint("CK_ubt_Undo_Kind", "Kind IN ('undo', 'redo')");
                });

            migrationBuilder.CreateIndex(
                name: "IX_ubt_Undo_TargetWriteId_Id",
                table: "ubt_Undo",
                columns: new[] { "TargetWriteId", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_ubt_Undo_UndoWriteId",
                table: "ubt_Undo",
                column: "UndoWriteId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ubt_Undo");

            migrationBuilder.DropColumn(
                name: "HiddenByUndo",
                table: "ubt_TaskNote");

            migrationBuilder.DropColumn(
                name: "HiddenByUndo",
                table: "ubt_Link");
        }
    }
}
