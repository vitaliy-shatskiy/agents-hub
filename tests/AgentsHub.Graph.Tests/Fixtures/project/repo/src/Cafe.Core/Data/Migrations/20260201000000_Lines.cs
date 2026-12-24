using Microsoft.EntityFrameworkCore.Migrations;

namespace Cafe.Core.Data.Migrations;

public partial class Lines : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // the customer table is created again after a rebuild: the first migration that created it is the one named
        migrationBuilder.CreateTable(
            name: "ord_Customer",
            columns: table => new { });
        migrationBuilder.CreateTable(
            name: "ord_Line",
            columns: table => new { });
    }
}
