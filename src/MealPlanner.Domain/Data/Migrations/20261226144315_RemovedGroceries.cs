using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MealPlanner.Domain.Data.Migrations;

/// <inheritdoc />
public partial class _20261226144315_RemovedGroceries : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "RemovedAt",
            table: "ShoppingListLines",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "RemovedByMemberId",
            table: "ShoppingListLines",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_ShoppingListLines_RemovedByMemberId",
            table: "ShoppingListLines",
            column: "RemovedByMemberId");

        migrationBuilder.AddForeignKey(
            name: "FK_ShoppingListLines_Members_RemovedByMemberId",
            table: "ShoppingListLines",
            column: "RemovedByMemberId",
            principalTable: "Members",
            principalColumn: "Id",
            onDelete: ReferentialAction.SetNull);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_ShoppingListLines_Members_RemovedByMemberId",
            table: "ShoppingListLines");

        migrationBuilder.DropIndex(
            name: "IX_ShoppingListLines_RemovedByMemberId",
            table: "ShoppingListLines");

        migrationBuilder.DropColumn(
            name: "RemovedAt",
            table: "ShoppingListLines");

        migrationBuilder.DropColumn(
            name: "RemovedByMemberId",
            table: "ShoppingListLines");
    }
}
