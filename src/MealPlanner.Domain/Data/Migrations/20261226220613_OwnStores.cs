using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MealPlanner.Domain.Data.Migrations;

/// <inheritdoc />
public partial class _20261226220613_OwnStores : Migration
{
    private static readonly string[] WithStore = ["ShoppingListLines", "PurchasedItems", "OrderRecords", "OrderDecisions"];

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // The two stores there were had numbers. What was bought in them keeps their names, whatever the household calls its stores later.
        foreach (var table in WithStore)
            migrationBuilder.Sql($"""ALTER TABLE "{table}" ALTER COLUMN "Store" TYPE text USING CASE "Store" WHEN 1 THEN 'Sam''s Club' ELSE 'Walmart' END;""");
        migrationBuilder.Sql("""
            ALTER TABLE "Staples" ALTER COLUMN "PreferredStore" DROP NOT NULL;
            ALTER TABLE "Staples" ALTER COLUMN "PreferredStore" TYPE text USING CASE "PreferredStore" WHEN 1 THEN 'Sam''s Club' END;
            """);

        migrationBuilder.CreateTable(
            name: "GroceryStores",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Name = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                SortOrder = table.Column<int>(type: "integer", nullable: false),
                Categories = table.Column<int[]>(type: "integer[]", nullable: false),
                OnlyInBulk = table.Column<bool>(type: "boolean", nullable: false),
                TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_GroceryStores", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "ItemPlaces",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Item = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                Category = table.Column<int>(type: "integer", nullable: true),
                Store = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ItemPlaces", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_GroceryStores_TenantId_SortOrder",
            table: "GroceryStores",
            columns: new[] { "TenantId", "SortOrder" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_ItemPlaces_TenantId_Item",
            table: "ItemPlaces",
            columns: new[] { "TenantId", "Item" },
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "GroceryStores");

        migrationBuilder.DropTable(
            name: "ItemPlaces");

        foreach (var table in WithStore)
            migrationBuilder.Sql($"""ALTER TABLE "{table}" ALTER COLUMN "Store" TYPE integer USING CASE "Store" WHEN 'Sam''s Club' THEN 1 ELSE 0 END;""");
        migrationBuilder.Sql("""
            ALTER TABLE "Staples" ALTER COLUMN "PreferredStore" TYPE integer USING CASE "PreferredStore" WHEN 'Sam''s Club' THEN 1 ELSE 0 END;
            ALTER TABLE "Staples" ALTER COLUMN "PreferredStore" SET NOT NULL;
            """);
    }
}
