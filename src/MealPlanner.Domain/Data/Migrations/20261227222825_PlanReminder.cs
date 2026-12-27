using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MealPlanner.Domain.Data.Migrations;

/// <inheritdoc />
public partial class _20261227222825_PlanReminder : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "PlanReminderDay",
            table: "Members",
            type: "integer",
            nullable: true);

        migrationBuilder.AddColumn<TimeOnly>(
            name: "PlanReminderTime",
            table: "Members",
            type: "time without time zone",
            nullable: false,
            defaultValue: new TimeOnly(17, 0));
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "PlanReminderDay",
            table: "Members");

        migrationBuilder.DropColumn(
            name: "PlanReminderTime",
            table: "Members");
    }
}
