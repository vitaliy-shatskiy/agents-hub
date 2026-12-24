using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AgentsHub.Ubt.Migrations
{
    /// <inheritdoc />
    public partial class Initial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ubt_Label",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Name = table.Column<string>(type: "TEXT", nullable: false),
                    Revision = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ubt_Label", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ubt_Org",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Name = table.Column<string>(type: "TEXT", nullable: false),
                    DataClass = table.Column<string>(type: "TEXT", nullable: false),
                    Revision = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ubt_Org", x => x.Id);
                    table.CheckConstraint("CK_ubt_Org_DataClass", "DataClass IN ('Personal', 'Work')");
                });

            migrationBuilder.CreateTable(
                name: "ubt_Project",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    OrgId = table.Column<long>(type: "INTEGER", nullable: false),
                    Key = table.Column<string>(type: "TEXT", nullable: false),
                    Name = table.Column<string>(type: "TEXT", nullable: false),
                    Colour = table.Column<string>(type: "TEXT", nullable: true),
                    Confirmed = table.Column<bool>(type: "INTEGER", nullable: false),
                    NextNumber = table.Column<long>(type: "INTEGER", nullable: false),
                    Revision = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ubt_Project", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ubt_Project_ubt_Org_OrgId",
                        column: x => x.OrgId,
                        principalTable: "ubt_Org",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ubt_Repo",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ProjectId = table.Column<long>(type: "INTEGER", nullable: false),
                    OrgId = table.Column<long>(type: "INTEGER", nullable: false),
                    Path = table.Column<string>(type: "TEXT", nullable: false, collation: "NOCASE"),
                    RemoteUrl = table.Column<string>(type: "TEXT", nullable: true),
                    Revision = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ubt_Repo", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ubt_Repo_ubt_Org_OrgId",
                        column: x => x.OrgId,
                        principalTable: "ubt_Org",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ubt_Repo_ubt_Project_ProjectId",
                        column: x => x.ProjectId,
                        principalTable: "ubt_Project",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ubt_Task",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    OrgId = table.Column<long>(type: "INTEGER", nullable: false),
                    ProjectId = table.Column<long>(type: "INTEGER", nullable: false),
                    Number = table.Column<long>(type: "INTEGER", nullable: false),
                    Type = table.Column<string>(type: "TEXT", nullable: false),
                    Title = table.Column<string>(type: "TEXT", nullable: false),
                    Status = table.Column<string>(type: "TEXT", nullable: false),
                    IsBlocked = table.Column<bool>(type: "INTEGER", nullable: false),
                    Priority = table.Column<string>(type: "TEXT", nullable: false),
                    Size = table.Column<string>(type: "TEXT", nullable: true),
                    Hours = table.Column<decimal>(type: "TEXT", nullable: true),
                    Description = table.Column<string>(type: "TEXT", nullable: true),
                    Design = table.Column<string>(type: "TEXT", nullable: true),
                    Acceptance = table.Column<string>(type: "TEXT", nullable: true),
                    DeferUntil = table.Column<long>(type: "INTEGER", nullable: true),
                    DueAt = table.Column<long>(type: "INTEGER", nullable: true),
                    ExternalSystem = table.Column<string>(type: "TEXT", nullable: true),
                    ExternalId = table.Column<string>(type: "TEXT", nullable: true),
                    ClaimedBy = table.Column<string>(type: "TEXT", nullable: true),
                    ClosedAt = table.Column<long>(type: "INTEGER", nullable: true),
                    ClosedReason = table.Column<string>(type: "TEXT", nullable: true),
                    CreatedAt = table.Column<long>(type: "INTEGER", nullable: false),
                    UpdatedAt = table.Column<long>(type: "INTEGER", nullable: false),
                    Revision = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ubt_Task", x => x.Id);
                    table.CheckConstraint("CK_ubt_Task_Priority", "Priority IN ('P0', 'P1', 'P2', 'P3', 'P4')");
                    table.CheckConstraint("CK_ubt_Task_Size", "Size IN ('XS', 'S', 'M', 'L')");
                    table.CheckConstraint("CK_ubt_Task_Status", "Status IN ('open', 'in_progress', 'waiting', 'deferred', 'watch', 'done', 'dropped')");
                    table.ForeignKey(
                        name: "FK_ubt_Task_ubt_Org_OrgId",
                        column: x => x.OrgId,
                        principalTable: "ubt_Org",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ubt_Task_ubt_Project_ProjectId",
                        column: x => x.ProjectId,
                        principalTable: "ubt_Project",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ubt_TaskLabel",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    TaskId = table.Column<long>(type: "INTEGER", nullable: false),
                    LabelId = table.Column<long>(type: "INTEGER", nullable: false),
                    OrgId = table.Column<long>(type: "INTEGER", nullable: false),
                    ProjectId = table.Column<long>(type: "INTEGER", nullable: false),
                    IsRemoved = table.Column<bool>(type: "INTEGER", nullable: false),
                    Revision = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ubt_TaskLabel", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ubt_TaskLabel_ubt_Label_LabelId",
                        column: x => x.LabelId,
                        principalTable: "ubt_Label",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ubt_TaskLabel_ubt_Org_OrgId",
                        column: x => x.OrgId,
                        principalTable: "ubt_Org",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ubt_TaskLabel_ubt_Project_ProjectId",
                        column: x => x.ProjectId,
                        principalTable: "ubt_Project",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ubt_TaskLabel_ubt_Task_TaskId",
                        column: x => x.TaskId,
                        principalTable: "ubt_Task",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ubt_TaskNote",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    TaskId = table.Column<long>(type: "INTEGER", nullable: false),
                    OrgId = table.Column<long>(type: "INTEGER", nullable: false),
                    ProjectId = table.Column<long>(type: "INTEGER", nullable: false),
                    Text = table.Column<string>(type: "TEXT", nullable: false),
                    CreatedAt = table.Column<long>(type: "INTEGER", nullable: false),
                    Revision = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ubt_TaskNote", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ubt_TaskNote_ubt_Org_OrgId",
                        column: x => x.OrgId,
                        principalTable: "ubt_Org",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ubt_TaskNote_ubt_Project_ProjectId",
                        column: x => x.ProjectId,
                        principalTable: "ubt_Project",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ubt_TaskNote_ubt_Task_TaskId",
                        column: x => x.TaskId,
                        principalTable: "ubt_Task",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ubt_Label_Name",
                table: "ubt_Label",
                column: "Name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ubt_Project_Key",
                table: "ubt_Project",
                column: "Key",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ubt_Project_OrgId",
                table: "ubt_Project",
                column: "OrgId");

            migrationBuilder.CreateIndex(
                name: "IX_ubt_Repo_OrgId",
                table: "ubt_Repo",
                column: "OrgId");

            migrationBuilder.CreateIndex(
                name: "IX_ubt_Repo_Path",
                table: "ubt_Repo",
                column: "Path",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ubt_Repo_ProjectId",
                table: "ubt_Repo",
                column: "ProjectId");

            migrationBuilder.CreateIndex(
                name: "IX_ubt_Task_ExternalSystem_ExternalId",
                table: "ubt_Task",
                columns: new[] { "ExternalSystem", "ExternalId" },
                unique: true,
                filter: "ExternalSystem IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ubt_Task_OrgId",
                table: "ubt_Task",
                column: "OrgId");

            migrationBuilder.CreateIndex(
                name: "IX_ubt_Task_ProjectId_Number",
                table: "ubt_Task",
                columns: new[] { "ProjectId", "Number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ubt_TaskLabel_LabelId",
                table: "ubt_TaskLabel",
                column: "LabelId");

            migrationBuilder.CreateIndex(
                name: "IX_ubt_TaskLabel_OrgId",
                table: "ubt_TaskLabel",
                column: "OrgId");

            migrationBuilder.CreateIndex(
                name: "IX_ubt_TaskLabel_ProjectId",
                table: "ubt_TaskLabel",
                column: "ProjectId");

            migrationBuilder.CreateIndex(
                name: "IX_ubt_TaskLabel_TaskId_LabelId",
                table: "ubt_TaskLabel",
                columns: new[] { "TaskId", "LabelId" },
                unique: true,
                filter: "IsRemoved = 0");

            migrationBuilder.CreateIndex(
                name: "IX_ubt_TaskNote_OrgId",
                table: "ubt_TaskNote",
                column: "OrgId");

            migrationBuilder.CreateIndex(
                name: "IX_ubt_TaskNote_ProjectId",
                table: "ubt_TaskNote",
                column: "ProjectId");

            migrationBuilder.CreateIndex(
                name: "IX_ubt_TaskNote_TaskId",
                table: "ubt_TaskNote",
                column: "TaskId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ubt_Repo");

            migrationBuilder.DropTable(
                name: "ubt_TaskLabel");

            migrationBuilder.DropTable(
                name: "ubt_TaskNote");

            migrationBuilder.DropTable(
                name: "ubt_Label");

            migrationBuilder.DropTable(
                name: "ubt_Task");

            migrationBuilder.DropTable(
                name: "ubt_Project");

            migrationBuilder.DropTable(
                name: "ubt_Org");
        }
    }
}
