using Microsoft.EntityFrameworkCore.Migrations;

namespace Cafe.Core.Data.Migrations;

public partial class Initial : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "ord_Order",
            columns: table => new { });
        migrationBuilder.CreateTable(
            name: "log_Change",
            columns: table => new { });
        migrationBuilder.CreateTable(
            name: "ord_Customer",
            columns: table => new { });
    }
}
