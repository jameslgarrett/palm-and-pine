using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MealPlanner.Domain.Data.Migrations
{
    /// <inheritdoc />
    public partial class ShopTogether : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "ClaimedByMemberId",
                table: "ShoppingListLines",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "GotByMemberId",
                table: "ShoppingListLines",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_ShoppingListLines_ClaimedByMemberId",
                table: "ShoppingListLines",
                column: "ClaimedByMemberId");

            migrationBuilder.CreateIndex(
                name: "IX_ShoppingListLines_GotByMemberId",
                table: "ShoppingListLines",
                column: "GotByMemberId");

            migrationBuilder.AddForeignKey(
                name: "FK_ShoppingListLines_Members_ClaimedByMemberId",
                table: "ShoppingListLines",
                column: "ClaimedByMemberId",
                principalTable: "Members",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_ShoppingListLines_Members_GotByMemberId",
                table: "ShoppingListLines",
                column: "GotByMemberId",
                principalTable: "Members",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ShoppingListLines_Members_ClaimedByMemberId",
                table: "ShoppingListLines");

            migrationBuilder.DropForeignKey(
                name: "FK_ShoppingListLines_Members_GotByMemberId",
                table: "ShoppingListLines");

            migrationBuilder.DropIndex(
                name: "IX_ShoppingListLines_ClaimedByMemberId",
                table: "ShoppingListLines");

            migrationBuilder.DropIndex(
                name: "IX_ShoppingListLines_GotByMemberId",
                table: "ShoppingListLines");

            migrationBuilder.DropColumn(
                name: "ClaimedByMemberId",
                table: "ShoppingListLines");

            migrationBuilder.DropColumn(
                name: "GotByMemberId",
                table: "ShoppingListLines");
        }
    }
}
