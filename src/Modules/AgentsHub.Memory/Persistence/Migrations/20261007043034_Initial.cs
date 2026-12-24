using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AgentsHub.Memory.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Initial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "mem_Card",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    OrgId = table.Column<long>(type: "INTEGER", nullable: false),
                    RealPath = table.Column<string>(type: "TEXT", nullable: false, collation: "NOCASE"),
                    Slug = table.Column<string>(type: "TEXT", nullable: false),
                    Description = table.Column<string>(type: "TEXT", nullable: true),
                    Type = table.Column<string>(type: "TEXT", nullable: true),
                    FrontmatterRaw = table.Column<string>(type: "TEXT", nullable: true),
                    BodyPlan = table.Column<string>(type: "TEXT", nullable: false),
                    LineEnding = table.Column<string>(type: "TEXT", nullable: false),
                    HasBom = table.Column<bool>(type: "INTEGER", nullable: false),
                    EndsWithNewline = table.Column<bool>(type: "INTEGER", nullable: false),
                    ContentHash = table.Column<string>(type: "TEXT", nullable: false),
                    IsArchived = table.Column<bool>(type: "INTEGER", nullable: false),
                    ImportedAt = table.Column<long>(type: "INTEGER", nullable: false),
                    Revision = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_mem_Card", x => x.Id);
                    table.CheckConstraint("CK_mem_Card_LineEnding", "LineEnding IN ('Lf', 'CrLf', 'Mixed')");
                    table.CheckConstraint("CK_mem_Card_Type", "Type IS NULL OR Type IN ('User', 'Feedback', 'Project', 'Reference')");
                });

            migrationBuilder.CreateTable(
                name: "mem_CardFact",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    CardId = table.Column<long>(type: "INTEGER", nullable: false),
                    FactId = table.Column<long>(type: "INTEGER", nullable: false),
                    OrgId = table.Column<long>(type: "INTEGER", nullable: false),
                    Ordinal = table.Column<int>(type: "INTEGER", nullable: false),
                    TextVariant = table.Column<string>(type: "TEXT", nullable: true),
                    WhyVariant = table.Column<string>(type: "TEXT", nullable: true),
                    HowVariant = table.Column<string>(type: "TEXT", nullable: true),
                    IsRemoved = table.Column<bool>(type: "INTEGER", nullable: false),
                    Revision = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_mem_CardFact", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "mem_CardVisibility",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    CardId = table.Column<long>(type: "INTEGER", nullable: false),
                    DirectoryId = table.Column<long>(type: "INTEGER", nullable: false),
                    OrgId = table.Column<long>(type: "INTEGER", nullable: false),
                    FileName = table.Column<string>(type: "TEXT", nullable: false),
                    IsRemoved = table.Column<bool>(type: "INTEGER", nullable: false),
                    Revision = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_mem_CardVisibility", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "mem_Directory",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    OrgId = table.Column<long>(type: "INTEGER", nullable: false),
                    ProjectId = table.Column<long>(type: "INTEGER", nullable: true),
                    Path = table.Column<string>(type: "TEXT", nullable: false, collation: "NOCASE"),
                    RealPath = table.Column<string>(type: "TEXT", nullable: false),
                    HasIndex = table.Column<bool>(type: "INTEGER", nullable: false),
                    State = table.Column<string>(type: "TEXT", nullable: false),
                    FlippedAt = table.Column<long>(type: "INTEGER", nullable: true),
                    Revision = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_mem_Directory", x => x.Id);
                    table.CheckConstraint("CK_mem_Directory_State", "State IN ('Shadow', 'Flipped')");
                });

            migrationBuilder.CreateTable(
                name: "mem_Fact",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    OrgId = table.Column<long>(type: "INTEGER", nullable: false),
                    ProjectId = table.Column<long>(type: "INTEGER", nullable: true),
                    Type = table.Column<string>(type: "TEXT", nullable: false),
                    Kind = table.Column<string>(type: "TEXT", nullable: true),
                    Text = table.Column<string>(type: "TEXT", nullable: false),
                    Why = table.Column<string>(type: "TEXT", nullable: true),
                    HowToApply = table.Column<string>(type: "TEXT", nullable: true),
                    NormalizedHash = table.Column<string>(type: "TEXT", nullable: false),
                    ValidFrom = table.Column<long>(type: "INTEGER", nullable: false),
                    ValidTo = table.Column<long>(type: "INTEGER", nullable: true),
                    SourceKind = table.Column<string>(type: "TEXT", nullable: false),
                    SourceRef = table.Column<string>(type: "TEXT", nullable: true),
                    SupersedesId = table.Column<long>(type: "INTEGER", nullable: true),
                    RetireReason = table.Column<string>(type: "TEXT", nullable: true),
                    MergedIntoId = table.Column<long>(type: "INTEGER", nullable: true),
                    VerifiedAt = table.Column<long>(type: "INTEGER", nullable: true),
                    CheckId = table.Column<string>(type: "TEXT", nullable: true),
                    CheckArgs = table.Column<string>(type: "TEXT", nullable: true),
                    IsStale = table.Column<bool>(type: "INTEGER", nullable: false),
                    StaleReason = table.Column<string>(type: "TEXT", nullable: true),
                    StaleAt = table.Column<long>(type: "INTEGER", nullable: true),
                    CreatedAt = table.Column<long>(type: "INTEGER", nullable: false),
                    UpdatedAt = table.Column<long>(type: "INTEGER", nullable: false),
                    Revision = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_mem_Fact", x => x.Id);
                    table.CheckConstraint("CK_mem_Fact_Type", "Type IN ('User', 'Feedback', 'Project', 'Reference')");
                });

            migrationBuilder.CreateTable(
                name: "mem_FactEmbedding",
                columns: table => new
                {
                    FactId = table.Column<long>(type: "INTEGER", nullable: false),
                    Model = table.Column<string>(type: "TEXT", nullable: false),
                    Dimensions = table.Column<int>(type: "INTEGER", nullable: false),
                    Vector = table.Column<byte[]>(type: "BLOB", nullable: false),
                    TextHash = table.Column<string>(type: "TEXT", nullable: false),
                    EmbeddedAt = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_mem_FactEmbedding", x => new { x.FactId, x.Model });
                });

            migrationBuilder.CreateTable(
                name: "mem_GeneratedFile",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    OrgId = table.Column<long>(type: "INTEGER", nullable: false),
                    Path = table.Column<string>(type: "TEXT", nullable: false, collation: "NOCASE"),
                    CardId = table.Column<long>(type: "INTEGER", nullable: true),
                    DirectoryId = table.Column<long>(type: "INTEGER", nullable: true),
                    ContentHash = table.Column<string>(type: "TEXT", nullable: false),
                    Content = table.Column<string>(type: "TEXT", nullable: false),
                    GeneratedAt = table.Column<long>(type: "INTEGER", nullable: false),
                    Revision = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_mem_GeneratedFile", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "mem_IndexLine",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    DirectoryId = table.Column<long>(type: "INTEGER", nullable: false),
                    OrgId = table.Column<long>(type: "INTEGER", nullable: false),
                    Ordinal = table.Column<int>(type: "INTEGER", nullable: false),
                    Raw = table.Column<string>(type: "TEXT", nullable: false),
                    Files = table.Column<string>(type: "TEXT", nullable: false),
                    IsRemoved = table.Column<bool>(type: "INTEGER", nullable: false),
                    Revision = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_mem_IndexLine", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "mem_PushedFact",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    SessionKey = table.Column<string>(type: "TEXT", nullable: false),
                    FactId = table.Column<long>(type: "INTEGER", nullable: false),
                    Turn = table.Column<int>(type: "INTEGER", nullable: false),
                    PushedAt = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_mem_PushedFact", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "mem_PushTurn",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    SessionKey = table.Column<string>(type: "TEXT", nullable: false),
                    Turn = table.Column<int>(type: "INTEGER", nullable: false),
                    FactsSent = table.Column<int>(type: "INTEGER", nullable: false),
                    CharsSent = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_mem_PushTurn", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_mem_Card_RealPath",
                table: "mem_Card",
                column: "RealPath",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_mem_Card_Slug",
                table: "mem_Card",
                column: "Slug");

            migrationBuilder.CreateIndex(
                name: "IX_mem_CardFact_CardId_Ordinal",
                table: "mem_CardFact",
                columns: new[] { "CardId", "Ordinal" },
                unique: true,
                filter: "IsRemoved = 0");

            migrationBuilder.CreateIndex(
                name: "IX_mem_CardFact_FactId",
                table: "mem_CardFact",
                column: "FactId");

            migrationBuilder.CreateIndex(
                name: "IX_mem_CardVisibility_CardId_DirectoryId",
                table: "mem_CardVisibility",
                columns: new[] { "CardId", "DirectoryId" },
                unique: true,
                filter: "IsRemoved = 0");

            migrationBuilder.CreateIndex(
                name: "IX_mem_CardVisibility_DirectoryId",
                table: "mem_CardVisibility",
                column: "DirectoryId");

            migrationBuilder.CreateIndex(
                name: "IX_mem_Directory_Path",
                table: "mem_Directory",
                column: "Path",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_mem_Fact_IsStale",
                table: "mem_Fact",
                column: "IsStale");

            migrationBuilder.CreateIndex(
                name: "IX_mem_Fact_OrgId_NormalizedHash",
                table: "mem_Fact",
                columns: new[] { "OrgId", "NormalizedHash" });

            migrationBuilder.CreateIndex(
                name: "IX_mem_GeneratedFile_Path",
                table: "mem_GeneratedFile",
                column: "Path",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_mem_IndexLine_DirectoryId_Ordinal",
                table: "mem_IndexLine",
                columns: new[] { "DirectoryId", "Ordinal" },
                unique: true,
                filter: "IsRemoved = 0");

            migrationBuilder.CreateIndex(
                name: "IX_mem_PushedFact_SessionKey_FactId",
                table: "mem_PushedFact",
                columns: new[] { "SessionKey", "FactId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_mem_PushTurn_SessionKey",
                table: "mem_PushTurn",
                column: "SessionKey",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "mem_Card");

            migrationBuilder.DropTable(
                name: "mem_CardFact");

            migrationBuilder.DropTable(
                name: "mem_CardVisibility");

            migrationBuilder.DropTable(
                name: "mem_Directory");

            migrationBuilder.DropTable(
                name: "mem_Fact");

            migrationBuilder.DropTable(
                name: "mem_FactEmbedding");

            migrationBuilder.DropTable(
                name: "mem_GeneratedFile");

            migrationBuilder.DropTable(
                name: "mem_IndexLine");

            migrationBuilder.DropTable(
                name: "mem_PushedFact");

            migrationBuilder.DropTable(
                name: "mem_PushTurn");
        }
    }
}
