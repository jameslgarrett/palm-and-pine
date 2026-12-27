using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MealPlanner.Domain.Data.Migrations;

/// <inheritdoc />
public partial class _20261227165825_ItemAisles : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "ItemAisles",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Item = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                Store = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                Aisle = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ItemAisles", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_ItemAisles_TenantId_Store_Item",
            table: "ItemAisles",
            columns: new[] { "TenantId", "Store", "Item" },
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "ItemAisles");
    }
}
