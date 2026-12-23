using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MealPlanner.Domain.Data.Migrations
{
    /// <inheritdoc />
    public partial class PutNeededItemsOnOneList : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "OnlyNeededItems",
                table: "ShoppingListLines",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<Guid>(
                name: "ShoppingListLineId",
                table: "NeededItems",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_NeededItems_ShoppingListLineId",
                table: "NeededItems",
                column: "ShoppingListLineId");

            migrationBuilder.AddForeignKey(
                name: "FK_NeededItems_ShoppingListLines_ShoppingListLineId",
                table: "NeededItems",
                column: "ShoppingListLineId",
                principalTable: "ShoppingListLines",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_NeededItems_ShoppingListLines_ShoppingListLineId",
                table: "NeededItems");

            migrationBuilder.DropIndex(
                name: "IX_NeededItems_ShoppingListLineId",
                table: "NeededItems");

            migrationBuilder.DropColumn(
                name: "OnlyNeededItems",
                table: "ShoppingListLines");

            migrationBuilder.DropColumn(
                name: "ShoppingListLineId",
                table: "NeededItems");
        }
    }
}
