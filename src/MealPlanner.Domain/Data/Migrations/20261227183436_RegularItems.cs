using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MealPlanner.Domain.Data.Migrations;

/// <inheritdoc />
public partial class _20261227183436_RegularItems : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "EveryWeeks",
            table: "Staples",
            type: "integer",
            nullable: false,
            defaultValue: 1);

        migrationBuilder.AddColumn<DateOnly>(
            name: "FirstWeek",
            table: "Staples",
            type: "date",
            nullable: false,
            defaultValue: new DateOnly(2024, 1, 1));
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "EveryWeeks",
            table: "Staples");

        migrationBuilder.DropColumn(
            name: "FirstWeek",
            table: "Staples");
    }
}
