using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AgentsHub.Ubt.Migrations
{
    /// <inheritdoc />
    public partial class Links : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ubt_Link",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    FromTaskId = table.Column<long>(type: "INTEGER", nullable: false),
                    ToTaskId = table.Column<long>(type: "INTEGER", nullable: false),
                    OrgId = table.Column<long>(type: "INTEGER", nullable: false),
                    ProjectId = table.Column<long>(type: "INTEGER", nullable: false),
                    Type = table.Column<string>(type: "TEXT", maxLength: 40, nullable: false),
                    IsRemoved = table.Column<bool>(type: "INTEGER", nullable: false),
                    Revision = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ubt_Link", x => x.Id);
                    table.CheckConstraint("CK_ubt_Link_NotSelf", "FromTaskId <> ToTaskId");
                    table.ForeignKey(
                        name: "FK_ubt_Link_ubt_Org_OrgId",
                        column: x => x.OrgId,
                        principalTable: "ubt_Org",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ubt_Link_ubt_Project_ProjectId",
                        column: x => x.ProjectId,
                        principalTable: "ubt_Project",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ubt_Link_ubt_Task_FromTaskId",
                        column: x => x.FromTaskId,
                        principalTable: "ubt_Task",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ubt_Link_ubt_Task_ToTaskId",
                        column: x => x.ToTaskId,
                        principalTable: "ubt_Task",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ubt_Task_Ready",
                table: "ubt_Task",
                columns: new[] { "ProjectId", "Status", "IsBlocked", "Priority", "Number" });

            migrationBuilder.CreateIndex(
                name: "IX_ubt_Link_FromTaskId_ToTaskId_Type",
                table: "ubt_Link",
                columns: new[] { "FromTaskId", "ToTaskId", "Type" },
                unique: true,
                filter: "IsRemoved = 0");

            migrationBuilder.CreateIndex(
                name: "IX_ubt_Link_OrgId",
                table: "ubt_Link",
                column: "OrgId");

            migrationBuilder.CreateIndex(
                name: "IX_ubt_Link_ProjectId",
                table: "ubt_Link",
                column: "ProjectId");

            migrationBuilder.CreateIndex(
                name: "IX_ubt_Link_ToTaskId",
                table: "ubt_Link",
                column: "ToTaskId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ubt_Link");

            migrationBuilder.DropIndex(
                name: "IX_ubt_Task_Ready",
                table: "ubt_Task");
        }
    }
}
