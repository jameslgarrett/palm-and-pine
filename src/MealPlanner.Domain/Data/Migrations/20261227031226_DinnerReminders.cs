using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MealPlanner.Domain.Data.Migrations;

/// <inheritdoc />
public partial class _20261227031226_DinnerReminders : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<TimeOnly>(
            name: "DinnerTime",
            table: "Profiles",
            type: "time without time zone",
            nullable: false,
            defaultValue: new TimeOnly(18, 0));

        migrationBuilder.AddColumn<int>(
            name: "StartReminder",
            table: "Members",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<int>(
            name: "StartReminderMinutes",
            table: "Members",
            type: "integer",
            nullable: false,
            defaultValue: 30);

        migrationBuilder.AddColumn<bool>(
            name: "ThawReminder",
            table: "Members",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<TimeOnly>(
            name: "ThawReminderTime",
            table: "Members",
            type: "time without time zone",
            nullable: false,
            defaultValue: new TimeOnly(19, 0));

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "RemindedUntil",
            table: "Households",
            type: "timestamp with time zone",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "DinnerTime",
            table: "Profiles");

        migrationBuilder.DropColumn(
            name: "StartReminder",
            table: "Members");

        migrationBuilder.DropColumn(
            name: "StartReminderMinutes",
            table: "Members");

        migrationBuilder.DropColumn(
            name: "ThawReminder",
            table: "Members");

        migrationBuilder.DropColumn(
            name: "ThawReminderTime",
            table: "Members");

        migrationBuilder.DropColumn(
            name: "RemindedUntil",
            table: "Households");
    }
}
